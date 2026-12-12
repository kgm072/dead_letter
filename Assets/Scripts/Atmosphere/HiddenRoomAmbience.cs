using DeadLetter.Interaction;
using DeadLetter.Player;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace DeadLetter.Atmosphere
{
    /// <summary>
    /// 비밀의 방 연출:
    ///  - 문을 열면 바로 방이 하얗게 빛남 (강한 등 + 빛 번짐). 화면 하얀 필터는 없음 (UI 는 그대로)
    ///    방 모델·책상·편지는 조명과 상관없이 스스로 밝게 빛나서(그림자 없음) 벽 모서리 그림자가 생기지 않음 (v103)
    ///    방 껍데기는 텍스처 없는 흰색 한 가지로 바뀌고, 모서리에 회색 띠를 그리는 SSAO 를 이 방에서만 끔 (v105)
    ///  - 문이 있는 벽도 안쪽에서 보면 완전히 하얀 벽 (안쪽에 하얀 판을 덧대고, 문틀·벽 조각도 하얗게).
    ///    문짝(손잡이 포함)만 텍스처 그대로, 문틀까지 나머지는 전부 흰색 (v109)
    ///    흰 판을 벽보다 12cm 앞에 세워 원래 벽 텍스처가 비치지 않게 (v110)
    ///  - 완전히 들어가면 문이 닫히고 잠김. 다시는 문과 상호작용할 수 없음 (탈출 불가)
    /// 게임 시작 때 스스로 생기며 씬 수정은 필요 없다.
    /// </summary>
    public sealed class HiddenRoomAmbience : MonoBehaviour
    {
        private Bounds room;
        // (v113) 실제 방 바닥 구역 (방 본체 + 문까지 이어진 통로). 방 모델의 사각 경계는 'ㄱ'자 통로 때문에
        //        옆 작업실(우체통 쪽)까지 덮어서, 거기 서기만 해도 하얗게 빛나던 문제 → 바닥 구역으로만 판정
        private readonly System.Collections.Generic.List<Bounds> zones = new();
        private Vector3 closedDoorCenter; private bool hasClosedCenter;
        private bool roomFound;
        private float nextScan;
        private Transform player;
        private HingedDoor door;
        private bool sealedIn;
        private float k;                 // 0 = 밖, 1 = 안 (빛 세기)
        private Light glow;
        private Volume volume;
        private UniversalAdditionalCameraData camData;
        private bool camPostBefore;
        private Texture2D edgeTex;
        // 방 모델·책상·편지가 조명 그림자 없이 스스로 밝게 빛나게 (벽 모서리 그림자가 안 보이게)
        private readonly System.Collections.Generic.List<Renderer> roomRenderers = new();
        private MaterialPropertyBlock mpb;
        private static readonly int SelfBrightnessId = Shader.PropertyToID("_SelfBrightness");
        private float appliedSelf = -1f;
        // 방 껍데기(벽·바닥·천장)는 텍스처 대신 한 가지 흰색으로 → 면이 바뀌는 모서리가 구분되지 않음
        private Renderer shell;
        private Texture shellTex;
        private bool shellFlat;
        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        // 화면 공간 그림자(SSAO): 모서리마다 회색 띠를 그림 → 이 방에 있는 동안만 끔
        private readonly System.Collections.Generic.List<ScriptableRendererFeature> ssaoOff = new();
        // 문 있는 벽: 방 안쪽에 덧대는 하얀 판 (한쪽 면만 보임 → 복도에서는 안 보임) (v107)
        private GameObject doorWall;
        private Material wallMat;
        // 방에 맞닿은 바깥 물체(복도 벽 바깥면 등): 방 안에 있는 동안만 통째로 흰색 (v111)
        private readonly System.Collections.Generic.List<Renderer> outerRenderers = new();
        private readonly System.Collections.Generic.Dictionary<Renderer, MaterialPropertyBlock> outerSaved = new();
        private bool outerWhite;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (FindAnyObjectByType<HiddenRoomAmbience>() != null) return;
            var go = new GameObject("Hidden Room Ambience");
            DontDestroyOnLoad(go);
            go.AddComponent<HiddenRoomAmbience>();
            SceneManager.sceneLoaded += (s, m) =>
            {
                var a = FindAnyObjectByType<HiddenRoomAmbience>();
                if (a != null) a.ResetForScene();
            };
        }

        private void ResetForScene()
        {
            roomFound = false; sealedIn = false; hasClosedCenter = false; k = 0f; player = null; door = null; nextScan = 0f;
            RestoreSsao();
            roomRenderers.Clear(); appliedSelf = -1f; shell = null; shellTex = null; shellFlat = false;
            RestoreOuter(); outerRenderers.Clear();
            if (doorWall != null) Destroy(doorWall);
            doorWall = null;
            if (glow != null) Destroy(glow.gameObject);
            if (volume != null) Destroy(volume.gameObject);
            glow = null; volume = null; camData = null;
        }

        private void Update()
        {
            if (!roomFound)
            {
                if (Time.unscaledTime < nextScan) return;
                nextScan = Time.unscaledTime + 1f;
                Find();
                if (!roomFound) return;
            }
            if (player == null)
            {
                FirstPersonController c = FindAnyObjectByType<FirstPersonController>();
                if (c == null) return;
                player = c.transform;
            }

            Vector3 p = player.position;
            bool inside = InZones(p, 0f);
            // 문턱을 넘어 충분히 들어오면(방 본체 안쪽) 문을 닫고 영원히 잠금
            Bounds deep = zones[0];
            float sh = Mathf.Min(1.0f, Mathf.Min(deep.size.x, deep.size.z) * 0.25f);
            deep.Expand(new Vector3(-sh * 2f, 0f, -sh * 2f));
            // (v149) 방 깊숙이 들어가기 전(통로·방 입구)에 뒤돌아 문을 열 수 있던 것:
            //  문 안쪽(방 쪽)으로 35cm 이상 들어와 있고 문이 닫혀 있으면 바로 봉인 (안에서는 문이 안 열림)
            bool pastDoor = false;
            if (door != null)
            {
                // 문이 열리면 문짝 가운데가 움직이므로, 닫혀 있을 때의 가운데를 기억해서 씀 (없으면 경첩 위치)
                if (!door.IsOpenOrMoving) { closedDoorCenter = door.WorldCenter; hasClosedCenter = true; }
                Vector3 dc = hasClosedCenter ? closedDoorCenter : door.transform.position;
                Vector3 toRoom = zones[0].center - dc; toRoom.y = 0f;
                Vector3 toP = p - dc; toP.y = 0f;
                pastDoor = toRoom.sqrMagnitude > 0.01f && Vector3.Dot(toP, toRoom.normalized) > 0.25f && InZones(p, 0.05f);
            }
            bool deepIn = p.x > deep.min.x && p.x < deep.max.x && p.z > deep.min.z && p.z < deep.max.z;
            // 개발자 모드로 문을 풀었더라도(DebugUnseal) 안에 들어오면 다시 봉인
            // (v152) 문이 열려 있어도 발을 들이는 순간(문 안쪽 25cm) 바로 봉인 → 문 열기/닫기 표시가 안 뜨고 문이 닫힘
            if (door != null && (!sealedIn || door.CanInteract(null)) && (deepIn || pastDoor))
            {
                sealedIn = true;
                door.SealShut();
                door.SetLocked(true);
                Debug.Log("[HiddenRoom] 비밀의 방에 들어옴 → 문 닫힘·잠김 (탈출 불가)");
            }

            // 문이 열리는 순간(또는 안에 있으면) 바로 하얗게 — 서서히 번지지 않음 (v106)
            // (친구 수정 병합) 밖으로 나가면 옆 작업실에 하얀 빛·블룸이 남지 않게 바로 끔
            bool doorOpen = door != null && door.IsOpenOrMoving;
            k = inside || doorOpen ? 1f : 0f;
            ApplyLight();
        }

        private void Find()
        {
            Renderer floor = null;
            Renderer ceiling = null;
            foreach (Transform t in FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (t.name == "Hidden Room Floor") t.TryGetComponent(out floor);
                if (t.name == "Hidden Room Ceiling") t.TryGetComponent(out ceiling);
                if (t.name == "Hidden Room Door Pivot" && t.TryGetComponent(out HingedDoor d)) door = d;
            }
            // The imported room mesh includes walls and can have a much wider axis-aligned
            // bound than the walkable room. Only the floor footprint may activate the effect.
            if (floor != null)
            {
                Bounds footprint = floor.bounds;
                Vector3 min = footprint.min;
                Vector3 max = footprint.max;
                min.x += 0.08f;
                min.z += 0.08f;
                min.y = footprint.max.y;
                max.x -= 0.08f;
                max.z -= 0.08f;
                max.y = ceiling != null ? Mathf.Max(min.y + 2f, ceiling.bounds.min.y) : min.y + 3.7f;
                room.SetMinMax(min, max);
                roomFound = true;
            }
            if (door == null)
                foreach (HingedDoor d in FindObjectsByType<HingedDoor>(FindObjectsSortMode.None))
                    if (d.name.Contains("Hidden") || d.name.Contains("비밀")) { door = d; break; }
            if (roomFound)
            {
                FindZones();
                CollectRoomRenderers();
                try { BuildDoorWall(); }
                catch (System.Exception e) { Debug.LogWarning("[HiddenRoom] 문 벽 하얗게 만들기 실패: " + e.Message); }
            }
        }

        /// <summary>바닥 구역: 'Hidden Room Floor'(방 본체), 'Hidden Connector Floor'(문까지 통로). 못 찾으면 방 모델 경계</summary>
        private void FindZones()
        {
            zones.Clear();
            foreach (string nm in new[] { "Hidden Room Floor", "Hidden Connector Floor" })
                foreach (Transform t in FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    if (t.name != nm) continue;
                    Bounds b;
                    if (t.TryGetComponent(out Collider c) && c.enabled && c.gameObject.activeInHierarchy) b = c.bounds;
                    else if (t.TryGetComponent(out Renderer r) && r.bounds.size.sqrMagnitude > 0.01f) b = r.bounds;
                    else b = new Bounds(t.position, Vector3.Scale(t.lossyScale, Vector3.one));
                    float top = b.max.y;
                    float ceil = Mathf.Max(room.max.y, top + 3.5f);
                    var z = new Bounds();
                    z.SetMinMax(new Vector3(b.min.x, top - 0.6f, b.min.z), new Vector3(b.max.x, ceil, b.max.z));
                    zones.Add(z);
                    break;
                }
            if (zones.Count == 0) zones.Add(room);
            Debug.Log($"[HiddenRoom] 비밀의 방 바닥 구역 {zones.Count}개로 판정 (작업실·우체통 쪽은 제외)");
        }

        /// <summary>p 가 비밀의 방(또는 문까지 통로) 바닥 위에 있는지. shrink: 가장자리에서 이만큼 안쪽만</summary>
        private bool InZones(Vector3 p, float shrink)
        {
            foreach (Bounds z in zones)
                if (p.x > z.min.x + shrink && p.x < z.max.x - shrink && p.z > z.min.z + shrink && p.z < z.max.z - shrink &&
                    p.y > z.min.y - 0.5f && p.y < z.max.y + 0.5f) return true;
            return false;
        }

        private bool TouchesZones(Bounds b, float pad)
        {
            foreach (Bounds z in zones)
            {
                Bounds e = z; e.Expand(new Vector3(pad * 2f, 0.6f, pad * 2f));
                if (e.Intersects(b)) return true;
            }
            return false;
        }

        /// <summary>
        /// 문이 있는 벽을 안쪽에서 완전히 하얗게: 벽 바로 안쪽에 흰 판(문 구멍 있음)을 세우고,
        /// 그 벽 근처의 작은 조각(문틀·벽 조각)도 하얗게 칠할 목록에 넣는다.
        /// 판은 방 안쪽을 향한 면만 그려져서 복도에서는 보이지 않는다.
        /// </summary>
        private void BuildDoorWall()
        {
            if (door == null || doorWall != null) return;

            // 문짝 크기 (문이 닫혀 있을 때 = 문 구멍)
            Renderer[] leafRs = door.GetComponentsInChildren<Renderer>(true);
            Bounds leaf = default; bool hasLeaf = false;
            foreach (Renderer r in leafRs)
                if (r.name.Contains("Leaf")) { leaf = r.bounds; hasLeaf = true; }
            if (!hasLeaf)
                foreach (Renderer r in leafRs)
                {
                    if (!hasLeaf) { leaf = r.bounds; hasLeaf = true; } else leaf.Encapsulate(r.bounds);
                }
            if (!hasLeaf) return;

            // 문에 가장 가까운 바닥 구역(통로) 기준 (v113)
            Bounds dz = zones[0];
            float bestZ = float.MaxValue;
            foreach (Bounds z in zones)
            {
                float d = (z.ClosestPoint(leaf.center) - leaf.center).sqrMagnitude;
                if (d < bestZ) { bestZ = d; dz = z; }
            }
            dz.max = new Vector3(dz.max.x, Mathf.Max(dz.max.y, this.room.max.y), dz.max.z);
            Bounds room = dz;          // 아래 계산은 이 구역 기준 (지역 변수로 가림)
            // 방 가운데 → 문 방향 = 벽의 바깥 방향 n
            Vector3 c = room.center;
            float dxMin = Mathf.Abs(leaf.center.x - room.min.x), dxMax = Mathf.Abs(leaf.center.x - room.max.x);
            float dzMin = Mathf.Abs(leaf.center.z - room.min.z), dzMax = Mathf.Abs(leaf.center.z - room.max.z);
            float best = Mathf.Min(Mathf.Min(dxMin, dxMax), Mathf.Min(dzMin, dzMax));
            Vector3 n = best == dxMin ? Vector3.left : best == dxMax ? Vector3.right : best == dzMin ? Vector3.back : Vector3.forward;
            Vector3 t = Vector3.Cross(Vector3.up, n).normalized;     // 벽을 따라가는 방향
            float S(Vector3 v) => Vector3.Dot(v, n);
            float T(Vector3 v) => Vector3.Dot(v, t);

            // 벽 안쪽 면 찾기: 문짝 안쪽 면, 벽 충돌체(문 옆을 향해 쏜 광선), 방 경계 중 가장 안쪽
            float sLeafIn = Mathf.Min(S(leaf.min), S(leaf.max));
            float sEdge = Mathf.Max(S(room.min), S(room.max));
            float sWall = Mathf.Min(sLeafIn, sEdge);
            float tMin = Mathf.Min(T(room.min), T(room.max)), tMax = Mathf.Max(T(room.min), T(room.max));
            // 문 구멍 = 문짝 크기 딱 맞게 → 문짝만 텍스처, 문틀은 흰 벽에 덮임 (v109)
            Bounds frame = leaf;
            float o0 = Mathf.Min(T(frame.min), T(frame.max)), o1 = Mathf.Max(T(frame.min), T(frame.max));
            var hits = new System.Collections.Generic.List<float>();
            float y = room.min.y + 1.2f;
            for (int i = 1; i < 10; i++)
            {
                float tt = Mathf.Lerp(tMin, tMax, i / 10f);
                if (tt > o0 - 0.3f && tt < o1 + 0.3f) continue;      // 문 구멍 쪽은 건너뜀
                Vector3 from = c - t * T(c) + t * tt;
                from.y = y;
                float nearest = float.MaxValue;
                foreach (RaycastHit h in Physics.RaycastAll(from, n, sEdge - S(from) + 1f, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (h.collider.GetComponentInParent<FirstPersonController>() != null) continue;
                    if (S(h.point) < sLeafIn - 0.6f) continue;       // 가구 등 (벽보다 한참 안쪽)
                    nearest = Mathf.Min(nearest, S(h.point));        // 광선마다 처음 닿은 벽만
                }
                if (nearest < float.MaxValue) hits.Add(nearest);
            }
            if (hits.Count > 0)
            {
                hits.Sort();
                sWall = Mathf.Min(sWall, hits[hits.Count / 2]);
            }
            // 벽 텍스처가 비쳐 보이지 않게 넉넉히 12cm 안쪽에 세움 (색이 한 가지라 단차는 안 보임) (v110)
            float sPanel = Mathf.Min(sWall, sLeafIn) - 0.12f;

            // 판 재질: 방 껍데기와 똑같은 흰색, 스스로 밝음, 뒷면 안 그림
            Shader sh = Shader.Find("DeadLetter/FlatDark");
            if (sh == null && shell != null && shell.sharedMaterial != null) sh = shell.sharedMaterial.shader;
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
            wallMat = new Material(sh) { name = "Hidden Room Door Wall (White)" };
            if (wallMat.HasProperty(BaseMapId)) wallMat.SetTexture(BaseMapId, Texture2D.whiteTexture);
            if (wallMat.HasProperty(BaseColorId)) wallMat.SetColor(BaseColorId, new Color(1f, 0.985f, 0.95f, 1f));
            if (wallMat.HasProperty(SelfBrightnessId)) wallMat.SetFloat(SelfBrightnessId, 1f);
            if (wallMat.HasProperty("_Cull")) wallMat.SetFloat("_Cull", 2f);

            float y0 = room.min.y, y1 = room.max.y;
            float a0 = tMin + 0.02f, a1 = tMax - 0.02f;
            float h0 = o0 + 0.005f, h1 = o1 - 0.005f, top = frame.max.y - 0.005f;
            doorWall = new GameObject("Hidden Room Door Wall (White)");
            doorWall.transform.SetParent(transform, false);
            void Quad(Transform parent, string nm, float ta, float tb, float ya, float yb)
            {
                if (tb - ta < 0.01f || yb - ya < 0.01f) return;
                var go = new GameObject(nm);
                go.transform.SetParent(parent, false);
                Vector3 P(float tt, float yy) { Vector3 v = n * sPanel + t * tt; v.y = yy; return v; }
                var m = new Mesh { name = nm };
                m.vertices = new[] { P(ta, ya), P(tb, ya), P(tb, yb), P(ta, yb) };
                m.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
                // 방 안쪽(-n)을 향하도록 감는 순서를 정함
                Vector3 nrm = Vector3.Cross(m.vertices[1] - m.vertices[0], m.vertices[2] - m.vertices[0]);
                m.triangles = Vector3.Dot(nrm, -n) > 0f ? new[] { 0, 1, 2, 0, 2, 3 } : new[] { 0, 2, 1, 0, 3, 2 };
                m.RecalculateNormals(); m.RecalculateBounds();
                go.AddComponent<MeshFilter>().sharedMesh = m;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = wallMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }
            Quad(doorWall.transform, "Left", a0, h0, y0, y1);
            Quad(doorWall.transform, "Right", h1, a1, y0, y1);
            Quad(doorWall.transform, "Top", h0, h1, top, y1);

            // 벽 가까이에 있는 작은 조각(문틀·벽 조각 등)도 하얗게 — 복도처럼 큰 물체·문짝은 제외
            float roomT = tMax - tMin;
            foreach (Renderer r in FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (r is ParticleSystemRenderer || roomRenderers.Contains(r)) continue;
                if (r.GetComponentInParent<HingedDoor>() != null || r.GetComponentInParent<FirstPersonController>() != null) continue;
                if (r.transform.IsChildOf(doorWall.transform)) continue;
                Bounds b = r.bounds;
                float bs0 = Mathf.Min(S(b.min), S(b.max)), bs1 = Mathf.Max(S(b.min), S(b.max));
                float bt0 = Mathf.Min(T(b.min), T(b.max)), bt1 = Mathf.Max(T(b.min), T(b.max));
                bool nearWall = bs1 > sWall - 0.5f && bs0 < sWall + 0.6f;
                bool withinRoom = bt0 > tMin - 0.3f && bt1 < tMax + 0.3f && b.size.y < room.size.y + 1f && bt1 - bt0 < roomT + 0.6f;
                bool sameFloor = b.center.y > room.min.y - 0.5f && b.center.y < room.max.y + 0.5f;
                if (nearWall && withinRoom && sameFloor) roomRenderers.Add(r);
            }
            // 방 경계에 걸친 나머지 물체(복도 모델 등) — 방 안에 있을 때만 통째로 흰색
            // (v113) 방 바닥 구역에 맞닿은 것만 (사각 경계 전체가 아니라)
            var names = new System.Text.StringBuilder();
            foreach (Renderer r in FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (r is ParticleSystemRenderer || roomRenderers.Contains(r)) continue;
                if (r.GetComponentInParent<HingedDoor>() != null || r.GetComponentInParent<FirstPersonController>() != null) continue;
                if (r.transform.IsChildOf(transform) || r.GetComponentInParent<Canvas>() != null) continue;
                if (!TouchesZones(r.bounds, 0.3f)) continue;
                outerRenderers.Add(r);
                names.Append(r.name).Append(", ");
            }
            Debug.Log("[HiddenRoom] 방 안에 있을 때 흰색으로 바뀌는 바깥 물체: " + names);
            appliedSelf = -1f;        // 새로 넣은 조각에도 다시 적용
            Debug.Log($"[HiddenRoom] 문 있는 벽 하얗게: 방향 {n}, 판 위치 {sPanel:0.00}");
        }

        /// <summary>비밀의 방 안에 있는 보이는 물체 (방 모델·책상·편지 등, 문 제외)</summary>
        private void CollectRoomRenderers()
        {
            roomRenderers.Clear();
            foreach (Renderer r in FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (r is ParticleSystemRenderer || r.GetComponentInParent<HingedDoor>() != null) continue;
                if (r.GetComponentInParent<FirstPersonController>() != null) continue;
                bool isRoom = r.name == "비밀의방";
                if (isRoom)
                {
                    shell = r;
                    Material sm = r.sharedMaterial;
                    shellTex = sm != null && sm.HasProperty(BaseMapId) ? sm.GetTexture(BaseMapId) : null;
                }
                bool inside = InZones(r.bounds.center, 0.3f);   // (v113) 방 바닥 구역 안의 것만
                if (isRoom || inside) roomRenderers.Add(r);
            }
        }

        private void ApplySelfBrightness(float v)
        {
            if (Mathf.Abs(v - appliedSelf) < 0.01f) return;
            appliedSelf = v;
            mpb ??= new MaterialPropertyBlock();
            foreach (Renderer r in roomRenderers)
            {
                if (r == null) continue;
                r.GetPropertyBlock(mpb);
                mpb.SetFloat(SelfBrightnessId, v);
                if (r != shell && v > 0.5f && !IsInsideProp(r))
                {
                    // 문 있는 벽 근처 조각: 방 껍데기와 같은 흰색 (v107)
                    mpb.SetTexture(BaseMapId, Texture2D.whiteTexture);
                    mpb.SetColor(BaseColorId, new Color(1f, 0.985f, 0.95f, 1f));
                }
                if (r == shell)
                {
                    // 반쯤 들어오면 방 껍데기를 텍스처 없는 따뜻한 흰색 한 가지로 (모서리·이음매가 안 보임)
                    bool flat = v > 0.5f;
                    if (flat)
                    {
                        mpb.SetTexture(BaseMapId, Texture2D.whiteTexture);
                        mpb.SetColor(BaseColorId, new Color(1f, 0.985f, 0.95f, 1f));
                    }
                    else if (shellFlat)
                    {
                        if (shellTex != null) mpb.SetTexture(BaseMapId, shellTex);
                        mpb.SetColor(BaseColorId, r.sharedMaterial != null && r.sharedMaterial.HasProperty(BaseColorId) ? r.sharedMaterial.GetColor(BaseColorId) : Color.white);
                    }
                    shellFlat = flat;
                }
                r.SetPropertyBlock(mpb);
            }
        }

        /// <summary>복도 모델 등 방에 맞닿은 바깥 물체를 통째로 흰색 (방 안에서는 복도가 안 보이므로 티 안 남)</summary>
        private void WhitenOuter()
        {
            if (outerWhite) return;
            outerWhite = true;
            mpb ??= new MaterialPropertyBlock();
            foreach (Renderer r in outerRenderers)
            {
                if (r == null) continue;
                var saved = new MaterialPropertyBlock();
                r.GetPropertyBlock(saved);
                outerSaved[r] = saved;
                r.GetPropertyBlock(mpb);
                mpb.SetTexture(BaseMapId, Texture2D.whiteTexture);
                mpb.SetColor(BaseColorId, new Color(1f, 0.985f, 0.95f, 1f));
                mpb.SetFloat(SelfBrightnessId, 1f);
                r.SetPropertyBlock(mpb);
            }
        }

        private void RestoreOuter()
        {
            if (!outerWhite) return;
            outerWhite = false;
            foreach (var kv in outerSaved)
                if (kv.Key != null) kv.Key.SetPropertyBlock(kv.Value);
            outerSaved.Clear();
        }

        /// <summary>방 안에 있는 소품(책상·편지 등)은 텍스처를 그대로 둠 — 벽 근처 조각만 흰색으로</summary>
        private bool IsInsideProp(Renderer r)
        {
            return InZones(r.bounds.center, 0.3f);
        }

        private void ApplyLight()
        {
            ApplySelfBrightness(1f);  // 방은 항상 그림자 없이 고르게 밝음 (문을 열면 처음부터 하얗게 보임)
            bool inRoom = player != null && InZones(player.position, 0f);
            if (inRoom || sealedIn) WhitenOuter(); else RestoreOuter();
            if (k > 0.05f) DisableSsao(); else RestoreSsao();
            if (k <= 0.001f)
            {
                if (glow != null) glow.enabled = false;
                if (volume != null) volume.weight = 0f;
                if (camData != null) { camData.renderPostProcessing = camPostBefore; camData = null; }
                return;
            }

            if (glow == null)
            {
                var g = new GameObject("Hidden Room Glow");
                glow = g.AddComponent<Light>();
                glow.type = LightType.Point;
                glow.color = new Color(1f, 0.97f, 0.9f);
                glow.shadows = LightShadows.None;
            }
            glow.enabled = true;
            Bounds gz = zones[0];
            glow.transform.position = new Vector3(gz.center.x, Mathf.Min(gz.max.y - 0.4f, gz.min.y + 0.6f + 2.4f), gz.center.z);
            glow.range = Mathf.Max(gz.size.x, gz.size.z) * 1.1f + 2f;
            glow.intensity = 9f * k * (0.94f + 0.06f * Mathf.Sin(Time.time * 7f));

            // 빛 번짐 (URP Bloom) — 카메라 후처리가 꺼져 있으면 이 방에 있는 동안만 켬
            if (volume == null)
            {
                var vg = new GameObject("Hidden Room Bloom");
                volume = vg.AddComponent<Volume>();
                volume.isGlobal = true;
                volume.priority = 50f;
                var profile = ScriptableObject.CreateInstance<VolumeProfile>();
                Bloom bloom = profile.Add<Bloom>(true);
                bloom.intensity.Override(6f);
                bloom.threshold.Override(0.6f);
                bloom.scatter.Override(0.85f);
                bloom.tint.Override(new Color(1f, 0.97f, 0.9f));
                ColorAdjustments ca = profile.Add<ColorAdjustments>(true);
                ca.postExposure.Override(1.2f);
                volume.sharedProfile = profile;
            }
            volume.weight = k;
            Camera cam = Camera.main;
            if (camData == null && cam != null && cam.TryGetComponent(out UniversalAdditionalCameraData data))
            {
                camData = data;
                camPostBefore = data.renderPostProcessing;
                data.renderPostProcessing = true;
            }
        }

        // (v106: 화면 전체에 씌우던 하얀 필터는 뺌 — UI 가 하얗게 바래지 않게)

        private static Texture2D MakeEdgeTexture()
        {
            const int n = 256;
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f;
                    float r = Mathf.Sqrt(u * u * 0.85f + v * v);       // 가로로 살짝 넓은 타원
                    float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.28f, 0.95f, r));
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255));
                }
            t.SetPixels32(px);
            t.Apply(false);
            return t;
        }

        /// <summary>URP 렌더러의 SSAO(화면 공간 주변광 가림) 기능을 잠시 끔 — 끝나면 반드시 되돌림</summary>
        private void DisableSsao()
        {
            if (ssaoOff.Count > 0) return;
            var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (asset == null) return;
            var field = typeof(UniversalRenderPipelineAsset).GetField("m_RendererDataList",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            if (field?.GetValue(asset) is not ScriptableRendererData[] list) return;
            foreach (ScriptableRendererData data in list)
            {
                if (data == null) continue;
                foreach (ScriptableRendererFeature f in data.rendererFeatures)
                    if (f != null && f.isActive && f.GetType().Name.Contains("ScreenSpaceAmbientOcclusion"))
                    {
                        f.SetActive(false);
                        ssaoOff.Add(f);
                    }
            }
        }

        private void RestoreSsao()
        {
            foreach (ScriptableRendererFeature f in ssaoOff)
                if (f != null) f.SetActive(true);
            ssaoOff.Clear();
        }

        private void OnApplicationQuit() => RestoreSsao();
        private void OnDisable() => RestoreSsao();

        private void OnDestroy()
        {
            RestoreSsao();
            if (camData != null) camData.renderPostProcessing = camPostBefore;
        }
    }
}
