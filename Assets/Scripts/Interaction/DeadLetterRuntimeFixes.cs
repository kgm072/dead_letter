using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DeadLetter.Interaction
{
    /// <summary>
    /// 씬 설정(편집기 자동 적용)과 상관없이 게임 중에 직접 처리하는 수정들.
    /// 메인 메뉴 동안 맵이 꺼져 있어도, 맵이 켜지는 순간 처리한다.
    ///  - 창구 유리 차단막 생성 (CounterGlassRuntime)
    ///  - 컨베이어 벨트 위(또는 그 위에 떠 있는) 장식 상자 제거
    /// 콘솔에 [RuntimeFixes] / [CounterGlass] 로 남긴다.
    /// </summary>
    public sealed class DeadLetterRuntimeFixes : MonoBehaviour
    {
        private bool glassDone, conveyorDone, hiddenRoomDone, identityReachDone;
        private static int conveyorTries, glassTries, hiddenTries;
        private float nextCheck;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Boot()
        {
            if (FindAnyObjectByType<DeadLetterRuntimeFixes>() != null) return;
            var go = new GameObject("DeadLetter Runtime Fixes");
            DontDestroyOnLoad(go);
            go.AddComponent<DeadLetterRuntimeFixes>();
            SceneManager.sceneLoaded += (s, m) =>
            {
                var fixes = FindAnyObjectByType<DeadLetterRuntimeFixes>();
                if (fixes != null) { fixes.glassDone = false; fixes.conveyorDone = false; fixes.hiddenRoomDone = false; fixes.identityReachDone = false; fixes.openingsDone = false; fixes.conveyorReachDone = false; fixes.counterGuardDone = false; fixes.doorVisualDone = false; Report.Clear(); hiddenTries = 0; fixes.nextCheck = 0f; }
            };
        }

        private void Update()
        {
            if (Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + 0.5f;

            if (!glassDone || !CounterGlassRuntime.Exists())
            {
                glassDone = CounterGlassRuntime.Build();
                if (!glassDone && ++glassTries == 40)
                    Debug.LogWarning($"[CounterGlass] 20초 동안 창구 책상을 찾지 못했습니다. 지금 씬: '{SceneManager.GetActiveScene().name}' ({SceneManager.GetActiveScene().path})");
            }
            if (!conveyorDone)
                conveyorDone = RemoveConveyorBoxes();
            if (!hiddenRoomDone)
                hiddenRoomDone = FixHiddenRoom();
            if (!identityReachDone)
                identityReachDone = WidenReach("DayOneIdentityMonitor");
            if (!conveyorReachDone)
                conveyorReachDone = WidenReach("Day2ConveyorTerminal");   // (v138) 컨베이어 단말기는 2일차부터 켜져서 따로 기다림
            if (!openingsDone)
                openingsDone = BuildConveyorOpenings();
            if (!counterGuardDone)
                counterGuardDone = RoomLightGuard.Setup("Counter Hall Door", "Counter Warm Light");
            if (!doorVisualDone)
                doorVisualDone = ReportAroundCounterDoor();
        }

        /// <summary>
        /// (v113) QA: 신원 확인 컴퓨터의 인식 영역이 좁음 → 모니터 둘레로 넓은 보이지 않는 상호작용 상자를 덧댐
        /// (신원 확인이 필요할 때만 켜져서 손님·편지를 가리지 않음)
        /// </summary>
        private static bool WidenReach(string only)
        {
            int n = 0;
            foreach (MonoBehaviour mb in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (mb == null) continue;
                string tn = mb.GetType().Name;
                if (tn != only) continue;
                // (v137) 판정을 실제 모델 조각 모양 그대로 하나씩 붙임 → 모니터·컨베이어의 어디를 봐도 상호작용
                if (tn == "DayOneIdentityMonitor")
                {
                    // 모니터는 창구 책상 모델 안에 같이 들어 있음 → 책상 모델에서 모니터 부분(솟은 덩어리)만 찾아 그 모양의 상자로
                    if (MonitorInDesk(mb.transform.position, mb.GetComponentsInChildren<Collider>(), out MeshFilter desk, out Bounds local, out Bounds world))
                    {
                        // (v141) 회전 계산 없이 월드 기준 상자로 (모니터 + 받침 + 책상 면까지), 원래 판정도 포함
                        var px = InteractionReachProxy.Create(mb, new Vector3(0.05f, 0.02f, 0.05f), world);
                        if (px != null) Note($"[RuntimeFixes] 모니터 판정 상자: 가운데 {px.transform.position}, 크기 {px.GetComponent<BoxCollider>().size} (모니터 {world.min} ~ {world.max})");
                        DisableOwnColliders(mb);   // 원래의 (모니터와 어긋난) 판정 상자는 끔
                        Note($"[RuntimeFixes] 신원 확인 컴퓨터 판정: 책상 모델 '{desk.name}' 속 모니터 부분 (크기 {Vector3.Scale(local.size, desk.transform.lossyScale)})");
                    }
                    else
                    {
                        InteractionReachProxy.Create(mb, new Vector3(0.15f, 0.1f, 0.15f));
                        Note("[RuntimeFixes] 신원 확인 컴퓨터 판정: 책상 모델 속 모니터를 못 찾아 기존 판정 둘레만 넓힘");
                    }
                    n++;
                }
                else if (tn == "Day2ConveyorTerminal")
                {
                    List<Renderer> parts = ConveyorParts(mb.transform.position);
                    int made = 0;
                    foreach (Renderer r in parts)
                        if (InteractionReachProxy.CreateFor(mb, r) != null) made++;
                    if (made == 0) InteractionReachProxy.Create(mb, new Vector3(0.3f, 0.25f, 0.3f));
                    n++;
                    Note($"[RuntimeFixes] 컨베이어 판정: 모델 조각 {made}개 ({string.Join(", ", parts.ConvertAll(p => p.name))})");
                }
            }
            return n > 0;
        }

        /// <summary>(v141) 화면 가운데(조준점)로 쏜 광선에 맞은 것들 (가까운 순)</summary>
        public static string AimReport()
        {
            Camera cam = Camera.main;
            if (cam == null) return "[조준] 카메라 없음\n";
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"[조준] 카메라 {cam.transform.position} 방향 {cam.transform.forward}");
            RaycastHit[] hs = Physics.RaycastAll(cam.transform.position, cam.transform.forward, 5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            System.Array.Sort(hs, (x, y) => x.distance.CompareTo(y.distance));
            int k = 0;
            foreach (RaycastHit h in hs)
            {
                string kinds = "";
                foreach (MonoBehaviour b in h.collider.GetComponentsInParent<MonoBehaviour>())
                    if (b is IInteractable) kinds += " [" + b.GetType().Name + "]";
                sb.AppendLine($"  {h.distance:0.00}m '{h.collider.name}' ({h.collider.GetType().Name}, 층 {LayerMask.LayerToName(h.collider.gameObject.layer)}){kinds}");
                if (++k >= 8) break;
            }
            if (hs.Length == 0) sb.AppendLine("  (맞은 것 없음)");
            return sb.ToString();
        }

        private static void DisableOwnColliders(MonoBehaviour mb)
        {
            foreach (Collider c in mb.GetComponentsInChildren<Collider>())
                if (!c.isTrigger) c.enabled = false;
        }

        private static bool IsGraybox(Transform t)
        {
            for (Transform p = t; p != null; p = p.parent) if (p.name.Contains("Graybox")) return true;
            return false;
        }

        private static bool NameHas(Renderer r, params string[] keys)
        {
            string n = r.name;
            var mf = r.GetComponent<MeshFilter>();
            string mn = mf != null && mf.sharedMesh != null ? mf.sharedMesh.name : "";
            string pn = r.transform.parent != null ? r.transform.parent.name : "";
            foreach (string k in keys)
                if (n.Contains(k) || mn.Contains(k) || pn.Contains(k)) return true;
            return false;
        }

        /// <summary>
        /// 창구 책상 모델(모니터·키보드가 한 메시에 들어 있음)에서 모니터 부분의 로컬 영역을 찾음.
        /// 붙어 있는 덩어리로 나눈 뒤: 가장 큰 덩어리 = 책상, 책상 면보다 15cm 이상 솟은 가장 높은 덩어리 + 근처 솟은 덩어리 + 바로 밑 받침 = 모니터
        /// </summary>
        private static bool MonitorInDesk(Vector3 near, Collider[] ownColliders, out MeshFilter desk, out Bounds local, out Bounds world)
        {
            desk = null; local = default; world = default;
            // (v139) 한글 이름 조합 방식 차이 → SceneNameUtil 로 찾음 (이름으로 못 찾으면 위치로)
            MeshRenderer dr = SceneNameUtil.FindCounterDesk();
            if (dr != null) desk = dr.GetComponent<MeshFilter>();
            if (desk == null || desk.sharedMesh == null) { desk = null; Note("[RuntimeFixes] 창구 책상 모델을 못 찾음"); return false; }
            Mesh mesh = desk.sharedMesh;
            Vector3[] v; int[] tris;
            try { v = mesh.vertices; tris = mesh.triangles; } catch { v = null; tris = null; }
            if (v == null || v.Length < 8) { Note($"[RuntimeFixes] 책상 '{desk.name}' 메시를 읽을 수 없음 (Read/Write 꺼짐?)"); return false; }
            Matrix4x4 l2w = desk.transform.localToWorldMatrix;

            int[] parent = new int[v.Length];
            for (int i = 0; i < v.Length; i++) parent[i] = i;
            int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
            var key = new Dictionary<Vector3Int, int>();
            float q = 2000f / Mathf.Max(1e-6f, mesh.bounds.size.magnitude);
            for (int i = 0; i < v.Length; i++)
            {
                var k = new Vector3Int(Mathf.RoundToInt(v[i].x * q), Mathf.RoundToInt(v[i].y * q), Mathf.RoundToInt(v[i].z * q));
                if (key.TryGetValue(k, out int j)) parent[Find(i)] = Find(j); else key[k] = i;
            }
            for (int i = 0; i + 2 < tris.Length; i += 3) { parent[Find(tris[i])] = Find(tris[i + 1]); parent[Find(tris[i])] = Find(tris[i + 2]); }
            var wb = new Dictionary<int, Bounds>(); var lb = new Dictionary<int, Bounds>(); var cnt = new Dictionary<int, int>();
            for (int i = 0; i < v.Length; i++)
            {
                int r = Find(i); Vector3 w = l2w.MultiplyPoint3x4(v[i]);
                if (wb.TryGetValue(r, out Bounds b)) { b.Encapsulate(w); wb[r] = b; Bounds l = lb[r]; l.Encapsulate(v[i]); lb[r] = l; }
                else { wb[r] = new Bounds(w, Vector3.zero); lb[r] = new Bounds(v[i], Vector3.zero); }
                cnt[r] = cnt.TryGetValue(r, out int c) ? c + 1 : 1;
            }
            if (wb.Count < 2) { Note($"[RuntimeFixes] 책상 '{desk.name}'이 한 덩어리라 모니터를 따로 못 찾음"); return false; }
            int body = -1, bodyCount = -1;
            foreach (var kv in cnt) if (kv.Value > bodyCount) { bodyCount = kv.Value; body = kv.Key; }
            float top = wb[body].max.y;
            int tallest = -1; float ty = float.MinValue;
            foreach (var kv in wb)
                if (kv.Key != body && kv.Value.max.y > top + 0.15f && kv.Value.max.y > ty) { ty = kv.Value.max.y; tallest = kv.Key; }
            if (tallest < 0) { Note($"[RuntimeFixes] 책상 '{desk.name}'에서 솟은 모니터 덩어리를 못 찾음 (덩어리 {wb.Count}개)"); return false; }
            Vector2 tc = new(wb[tallest].center.x, wb[tallest].center.z);
            var mon = new List<int>();
            foreach (var kv in wb)
                if (kv.Key != body && kv.Value.max.y > top + 0.15f && (new Vector2(kv.Value.center.x, kv.Value.center.z) - tc).magnitude < 0.6f) mon.Add(kv.Key);
            Bounds monW = wb[mon[0]]; foreach (int g in mon) monW.Encapsulate(wb[g]);
            Bounds foot = monW; foot.Expand(new Vector3(0.12f, 0f, 0.12f));
            foreach (var kv in wb)
            {
                if (kv.Key == body || mon.Contains(kv.Key)) continue;
                Vector3 c = kv.Value.center;
                if (c.x > foot.min.x && c.x < foot.max.x && c.z > foot.min.z && c.z < foot.max.z && kv.Value.min.y > top - 0.05f && kv.Value.max.y <= monW.max.y)
                    mon.Add(kv.Key);
            }
            local = lb[mon[0]]; foreach (int g in mon) local.Encapsulate(lb[g]);
            // (v140) 모니터 윗부분만 잡히던 것 → 아래쪽(책상과 붙어 한 덩어리로 묶인 몸통·받침)까지 책상 면 높이로 내림
            {
                Vector3 c = monW.center;
                // (v141) 모니터 둘레 바로 바깥 네 곳에서 아래로 쏴서 책상 면 높이를 찾음
                float floorY = monW.min.y;
                Vector3[] around =
                {
                    new(monW.min.x - 0.08f, 0f, c.z), new(monW.max.x + 0.08f, 0f, c.z),
                    new(c.x, 0f, monW.min.z - 0.08f), new(c.x, 0f, monW.max.z + 0.08f)
                };
                foreach (Vector3 p0 in around)
                {
                    Vector3 st = new(p0.x, monW.max.y + 0.05f, p0.z);
                    RaycastHit[] hs = Physics.RaycastAll(st, Vector3.down, 1.2f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                    float bestY = float.MinValue;
                    foreach (RaycastHit h in hs)
                    {
                        if (h.collider.GetComponent<InteractionReachProxy>() != null || h.normal.y < 0.6f) continue;
                        if (h.point.y > bestY) bestY = h.point.y;
                    }
                    if (bestY > monW.min.y - 0.6f && bestY < floorY) floorY = bestY;
                }
                floorY = Mathf.Max(floorY, monW.min.y - 0.6f);
                Vector3 lowLocal = desk.transform.InverseTransformPoint(new Vector3(c.x, floorY, c.z));
                Vector3 upLocal = desk.transform.InverseTransformDirection(Vector3.up);
                // 로컬에서 '위' 축 찾기 (모델이 눕혀져 있어도)
                int ax = Mathf.Abs(upLocal.x) > Mathf.Abs(upLocal.y) ? (Mathf.Abs(upLocal.x) > Mathf.Abs(upLocal.z) ? 0 : 2) : (Mathf.Abs(upLocal.y) > Mathf.Abs(upLocal.z) ? 1 : 2);
                Vector3 mn = local.min, mx = local.max;
                if (upLocal[ax] > 0f) mn[ax] = Mathf.Min(mn[ax], lowLocal[ax]); else mx[ax] = Mathf.Max(mx[ax], lowLocal[ax]);
                local.SetMinMax(mn, mx);
                world = monW;
                world.SetMinMax(new Vector3(monW.min.x, floorY, monW.min.z), monW.max);
                // 원래 판정 상자(모니터에 맞춰 두었던 것)도 포함
                foreach (Collider oc in ownColliders)
                {
                    if (oc == null || !oc.enabled || oc.isTrigger) continue;
                    Bounds ob = oc.bounds;
                    for (int k = 0; k < 8; k++)
                        local.Encapsulate(desk.transform.InverseTransformPoint(ob.center + Vector3.Scale(ob.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1))));
                }
                Note($"[RuntimeFixes] 모니터 판정 아래로 넓힘: 바닥 높이 {floorY:0.00} (모니터 아래 {monW.min.y - floorY:0.00}m)");
            }
            return true;
        }

        /// <summary>컨베이어 모델 조각 (단말기 근처 6m 안, 이름에 컨베이어)</summary>
        public static List<Renderer> ConveyorParts(Vector3 near, bool anywhere = false)
        {
            // (v139) 맥에서 만든 한글 이름은 글자 조합 방식이 달라 그냥 비교하면 못 찾음 → SceneNameUtil(조합 방식 맞춰 비교) 사용
            var list = new List<Renderer>();
            foreach (MeshRenderer r in SceneNameUtil.FindConveyors())
            {
                if (r == null || r.name.StartsWith("Conveyor Opening")) continue;
                Bounds rb = r.bounds;
                if (!anywhere && Vector3.Distance(rb.ClosestPoint(near), near) > 8f) continue;
                list.Add(r);
            }
            return list;
        }

        // ---------------- (v137) 컨베이어 양쪽 끝 검은 입출구 (실행 중에 직접 만듦) ----------------

        private bool openingsDone, conveyorReachDone, counterGuardDone, doorVisualDone;

        /// <summary>
        /// (v150) v148 의 '문 모델 위치 맞춤'은 엉뚱하게 창구 바깥 문을 옮겨서 뺐음.
        /// 대신 창구 안쪽 문 주변(문 중심 ±1.6m)에 보이는 물체들을 진단에 적음 → 깜빡이는 겹친 면을 찾는 용도
        /// </summary>
        private static bool ReportAroundCounterDoor()
        {
            HingedDoor door = null;
            foreach (HingedDoor d in FindObjectsByType<HingedDoor>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (d.name.StartsWith("Counter Hall Door")) { door = d; break; }
            if (door == null) return false;
            Vector3 c = door.WorldCenter;
            var area = new Bounds(c, new Vector3(3.2f, 3.2f, 3.2f));
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"[창구 문 주변] 문 '{door.name}' 가운데 {c} (문 열림 {door.IsOpenOrMoving})");
            int k = 0;
            foreach (Renderer r in FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (r == null || !r.enabled || r is ParticleSystemRenderer) continue;
                Bounds b = r.bounds;
                if (!b.Intersects(area)) continue;
                if (b.size.magnitude > 60f) { sb.AppendLine($"  (큰 모델) '{r.name}' {b.min}~{b.max}"); continue; }
                string mat = r.sharedMaterial != null ? r.sharedMaterial.name : "-";
                sb.AppendLine($"  '{r.name}' (부모 '{(r.transform.parent != null ? r.transform.parent.name : "-")}') {b.min:F2}~{b.max:F2} 재질 {mat}");
                if (++k >= 40) break;
            }
            foreach (Light l in FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (l.type != LightType.Directional && Vector3.Distance(l.transform.position, c) < l.range + 1f)
                    sb.AppendLine($"  조명 '{l.name}' {l.transform.position:F1} 범위 {l.range:0.0} 켜짐 {l.enabled} 그림자 {l.shadows}");
            Note(sb.ToString().TrimEnd());
            return true;
        }

        /// <summary>(v138) 진단 내용 (개발자 모드 '진단 내용 복사' 버튼으로 복사)</summary>
        public static readonly System.Text.StringBuilder Report = new();
        private static void Note(string line) { Report.AppendLine(line); Debug.Log(line); }

        private static bool BuildConveyorOpenings()
        {
            // 예전 에디터 자동 설정이 만든 것은 지움 (안 보이거나 엉뚱한 곳에 있었음)
            foreach (Transform t in FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (t != null && t.parent == null && t.name.StartsWith("Conveyor Openings (v1") ) Destroy(t.gameObject);

            // (v138) 1일차에는 컨베이어 단말기가 꺼져 있어서 못 만들던 것 → 단말기 없이도 컨베이어 모델로 만듦
            MonoBehaviour term = null;
            foreach (MonoBehaviour mb in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (mb != null && mb.GetType().Name == "Day2ConveyorTerminal") { term = mb; break; }
            List<Renderer> parts = ConveyorParts(term != null ? term.transform.position : Vector3.zero, term == null);
            if (parts.Count == 0) { Note("[ConveyorOpening v140] 컨베이어 모델을 찾지 못했습니다 (이름에 콘베이어/컨베이어/Conveyor)."); return true; }

            // 꼭짓점 (메시를 읽을 수 없으면 조각마다 회전된 상자 꼭짓점 8개)
            var pts = new List<Vector3>();
            bool readable = true;
            foreach (Renderer r in parts)
            {
                Mesh mesh = r.GetComponent<MeshFilter>()?.sharedMesh;
                if (mesh == null) continue;
                Matrix4x4 l2w = r.transform.localToWorldMatrix;
                Vector3[] v = null;
                if (mesh.isReadable || Application.isEditor) { try { v = mesh.vertices; } catch { v = null; } }
                if (v != null && v.Length > 0)
                {
                    int step = Mathf.Max(1, v.Length / 20000);
                    for (int i = 0; i < v.Length; i += step) pts.Add(l2w.MultiplyPoint3x4(v[i]));
                }
                else
                {
                    readable = false;
                    Bounds mb = mesh.bounds;
                    for (int i = 0; i < 8; i++)
                        pts.Add(l2w.MultiplyPoint3x4(mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1))));
                }
            }
            if (pts.Count < 8) return true;
            var b = new Bounds(pts[0], Vector3.zero);
            foreach (Vector3 p in pts) b.Encapsulate(p);
            float topY = b.max.y;
            float upper = b.min.y + b.size.y * 0.55f;

            Shader sh = Shader.Find("DeadLetter/FlatDark");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            var mat = new Material(sh) { name = "Conveyor Opening Black" };
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.black);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.black);
            if (mat.HasProperty("_SelfBrightness")) mat.SetFloat("_SelfBrightness", 0f);

            var root = new GameObject("Conveyor Openings (v140 runtime)");
            var log = new System.Text.StringBuilder();
            int made = 0;
            Vector3[] dirs = { Vector3.right, Vector3.left, Vector3.forward, Vector3.back };
            foreach (Vector3 dir in dirs)
            {
                Vector3 side = Vector3.Cross(Vector3.up, dir).normalized;
                float face = Mathf.Max(Vector3.Dot(b.max, dir), Vector3.Dot(b.min, dir));
                float faceLen = Mathf.Abs(Vector3.Dot(b.size, side));
                float l0 = float.MaxValue, l1 = float.MinValue; int cnt = 0;
                foreach (Vector3 p in pts)
                {
                    if (p.y < upper) continue;
                    if (face - Vector3.Dot(p, dir) > 0.1f) continue;
                    float l = Vector3.Dot(p, side);
                    l0 = Mathf.Min(l0, l); l1 = Mathf.Max(l1, l); cnt++;
                }
                if (cnt < 2) continue;
                float width = l1 - l0;
                if (width < 0.25f || width > faceLen * 0.8f)
                {
                    log.AppendLine($"  {dir}: 폭 {width:0.00}/{faceLen:0.00}m → 벨트 끝이 아님");
                    continue;
                }
                float lm = (l0 + l1) * 0.5f;
                // 벽 찾기 (여러 높이, 컨베이어 자신은 무시, 마주 보는 면만)
                bool found = false; RaycastHit hit = default;
                foreach (float hy in new[] { topY + 0.2f, topY - 0.05f, topY + 0.45f })
                {
                    Vector3 start = dir * (face - 0.3f) + side * lm; start.y = hy;
                    RaycastHit[] hs = Physics.RaycastAll(start, dir, 1.4f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                    System.Array.Sort(hs, (x, y) => x.distance.CompareTo(y.distance));
                    foreach (RaycastHit hh in hs)
                    {
                        bool own = false;
                        foreach (Renderer r in parts) if (hh.collider.transform == r.transform || hh.collider.transform.IsChildOf(r.transform) || r.transform.IsChildOf(hh.collider.transform)) { own = true; break; }
                        if (own || hh.collider.GetComponent<InteractionReachProxy>() != null) continue;
                        if (Vector3.Dot(hh.normal, -dir) < 0.7f) continue;
                        hit = hh; found = true; break;
                    }
                    if (found) break;
                }
                // (v140) 벽에 맞닿은 벨트 끝에만 (벽이 없거나 30cm보다 멀면 안 만듦)
                if (!found) { log.AppendLine($"  {dir}: 벽이 없어 건너뜀"); continue; }
                if (Vector3.Dot(hit.point, dir) - face > 0.3f) { log.AppendLine($"  {dir}: 벽이 멀어서 건너뜀"); continue; }
                float wallD = Vector3.Dot(hit.point, dir);
                float w = width + 0.14f, h = 0.6f;
                var q = GameObject.CreatePrimitive(PrimitiveType.Cube);
                q.name = "Conveyor Opening";
                Destroy(q.GetComponent<Collider>());
                q.transform.SetParent(root.transform, false);
                // (v146) 얇은 판이 벽 앞에 떠 보이던 것 → 60cm 두께의 검은 덩어리로, 앞면은 그대로 두고 뒤쪽은 벽 속으로 파묻음
                const float Depth = 0.6f;
                float front = wallD - 0.012f;
                Vector3 c = dir * (front + Depth * 0.5f) + side * lm;
                c.y = topY - 0.12f + h * 0.5f;
                q.transform.SetPositionAndRotation(c, Quaternion.LookRotation(dir, Vector3.up));
                q.transform.localScale = new Vector3(w, h, Depth);
                var mr = q.GetComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                made++;
                log.AppendLine($"  {dir}: 입출구 {w:0.00}x{h:0.00}m ({(found ? "벽 " + hit.collider.name : "벨트 끝에 붙임")})");
            }
            Note($"[ConveyorOpening v140] 입출구 {made}곳 (조각 {parts.Count}개, 꼭짓점 {(readable ? "읽음" : "못 읽어 상자로 계산")})\n{log}");
            if (made == 0) Destroy(root);
            return true;
        }

        // ---------------- 비밀의 방: 퓨즈박스 삭제, 흰 편지를 책상 위로 ----------------

        /// <summary>비밀의 방에 있던 임시 맵 소품·조명 (실제 방 모델로 바뀌면서 필요 없어짐)</summary>
        public static readonly string[] HiddenGrayboxProps =
        {
            "Interactable Fuse Box", "Hidden Engine", "Hidden Pipe Rack", "Hidden Tool Cabinet",
            "Hidden Engine Red Glow", "Hidden Engine Red Glow (Room Fill)"
        };

        private static bool FixHiddenRoom()
        {
            // 퓨즈박스(상호작용 패널 + 붙은 부품) 삭제
            int fuse = 0;
            foreach (TinyFuseBox box in FindObjectsByType<TinyFuseBox>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                Destroy(box.gameObject);
                fuse++;
            }
            // 임시 맵(그레이박스)으로 만든 비밀의 방 소품·빨간 조명도 끔 (실제 방 모델은 책상·편지만 있음)
            foreach (Transform t in FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (System.Array.IndexOf(HiddenGrayboxProps, t.name) >= 0 && t.gameObject.activeSelf)
                {
                    t.gameObject.SetActive(false);
                    fuse++;
                }

            Transform letter = null;
            Renderer desk = null, memo = null;
            foreach (Transform t in FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (t.name == "Ending White Letter") letter = t;
                if (!t.TryGetComponent(out Renderer r)) continue;
                string n = t.name;
                bool hidden = n.Contains("히든") || n.Contains("비밀");
                if (hidden && n.Contains("책상") && (desk == null || r.bounds.size.sqrMagnitude > desk.bounds.size.sqrMagnitude)) desk = r;
                if (hidden && n.Contains("메모")) memo = r;
            }
            if (letter == null || desk == null || !desk.gameObject.activeInHierarchy)
            {
                if (++hiddenTries == 60)
                    Debug.Log($"[RuntimeFixes] 비밀의 방: 퓨즈박스 {fuse}개 삭제 / 흰 편지 {(letter != null ? "있음" : "없음")}, 책상 {(desk != null ? desk.name : "못 찾음")} → 편지 위치 그대로");
                return hiddenTries > 60;   // 맵이 켜질 때까지 기다림
            }

            // 임시 흰 상자(봉투 자리표시)는 숨기고, 상호작용은 책상 위 진짜 흰 편지(히든룸-메모지)에 겹쳐 둠 (v106)
            foreach (Renderer pr in letter.GetComponentsInChildren<Renderer>(true)) pr.enabled = false;
            if (memo != null)
            {
                Bounds mb0 = memo.bounds;
                letter.SetPositionAndRotation(mb0.center, Quaternion.identity);
                if (letter.TryGetComponent(out BoxCollider bc))
                {
                    bc.center = Vector3.zero;
                    bc.size = new Vector3(Mathf.Max(0.12f, mb0.size.x + 0.04f), Mathf.Max(0.04f, mb0.size.y + 0.04f), Mathf.Max(0.12f, mb0.size.z + 0.04f));
                }
                Debug.Log($"[RuntimeFixes] 비밀의 방: 퓨즈박스 {fuse}개 삭제, 임시 흰 상자 숨기고 상호작용을 흰 편지 '{memo.name}' 에 겹침 ({letter.position})");
                return true;
            }

            Bounds b = desk.bounds;
            bool alongX = b.size.x >= b.size.z;
            Vector3 axis = alongX ? Vector3.right : Vector3.forward;
            float half = (alongX ? b.extents.x : b.extents.z) * 0.8f;
            Vector3 spot = new(b.center.x, 0f, b.center.z);
            // 메모지와 겹치지 않는 자리 (가운데 → 양옆 순서)
            foreach (float k in new[] { 0f, 0.35f, -0.35f, 0.6f, -0.6f, 0.85f, -0.85f })
            {
                Vector3 c = new Vector3(b.center.x, 0f, b.center.z) + axis * (half * k);
                if (memo != null)
                {
                    Bounds mb = memo.bounds; mb.Expand(new Vector3(0.36f, 10f, 0.36f));
                    if (mb.Contains(new Vector3(c.x, mb.center.y, c.z))) continue;
                }
                spot = c;
                break;
            }
            float top = b.max.y;
            RaycastHit[] hits = Physics.RaycastAll(new Vector3(spot.x, b.max.y + 0.3f, spot.z), Vector3.down, b.size.y + 0.5f,
                                                   Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            System.Array.Sort(hits, (x, y) => x.distance.CompareTo(y.distance));
            foreach (RaycastHit h in hits)
                if (!h.collider.transform.IsChildOf(letter) && h.point.y > b.min.y + 0.3f && h.point.y <= b.max.y + 0.01f)
                {
                    top = h.point.y;
                    break;
                }
            letter.position = new Vector3(spot.x, top + 0.0125f, spot.z);
            letter.rotation = Quaternion.LookRotation(alongX ? Vector3.forward : Vector3.right, Vector3.up);   // 긴 쪽이 책상 따라
            Debug.Log($"[RuntimeFixes] 비밀의 방: 퓨즈박스 {fuse}개 삭제, 흰 편지를 책상 '{desk.name}' 위로 옮김 ({letter.position})");
            return true;
        }

        // ---------------- 컨베이어 위 상자 ----------------

        private static bool IsConveyorMesh(MeshFilter mf) =>
            mf != null && SceneNameUtil.HasAny(mf, "콘베이어", "컨베이어") && !SceneNameUtil.IsGraybox(mf.transform);

        /// <summary>게임에 쓰는 물체(상호작용·업무 스크립트)인지 — 자기와 위로 3단계까지만 봄</summary>
        private static bool HasGameplay(Transform t)
        {
            int depth = 0;
            for (Transform p = t; p != null && depth < 4; p = p.parent, depth++)
            {
                foreach (MonoBehaviour mb in p.GetComponents<MonoBehaviour>())
                {
                    if (mb == null) continue;
                    if (mb is IInteractable) return true;
                    string ns = mb.GetType().Namespace ?? string.Empty;
                    if (ns.StartsWith("DeadLetter.Mail") || ns.StartsWith("DeadLetter.Endings") || ns.StartsWith("DeadLetter.Characters")) return true;
                }
                if (p.GetComponent<Light>() != null) return true;
            }
            foreach (Transform c in t.GetComponentsInChildren<Transform>(true))
                if (c.GetComponent<Light>() != null || c.GetComponent<IInteractable>() != null) return true;
            return false;
        }

        private static bool RemoveConveyorBoxes()
        {
            if (SceneNameUtil.FindConveyors().Count == 0) return ++conveyorTries > 120;   // 아직 맵이 안 켜짐
            List<Renderer> boxes = SceneNameUtil.FindBoxesOverConveyor(out Bounds cb, out string cname);
            var names = new List<string>();
            foreach (Renderer r in boxes)
            {
                if (r == null) continue;
                names.Add(r.name);
                r.gameObject.SetActive(false);
            }
            Debug.Log($"[RuntimeFixes] 컨베이어 위 장식 상자 {names.Count}개 삭제" + (names.Count > 0 ? ": " + string.Join(", ", names) : "") +
                      $" (컨베이어 '{cname}' 범위 {cb.min} ~ {cb.max})");
            return true;
        }

        /// <summary>컨베이어가 차지한 바닥 영역 위(벨트 위나 그 위 공중)에 있는 상자 크기의 물체인지</summary>
        private static bool OverConveyor(Bounds b, Bounds cb)
        {
            float big = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
            if (big > 1.4f || big < 0.12f) return false;
            if (b.center.x < cb.min.x + 0.03f || b.center.x > cb.max.x - 0.03f ||
                b.center.z < cb.min.z + 0.03f || b.center.z > cb.max.z - 0.03f) return false;
            return b.min.y >= cb.min.y + 0.15f && b.max.y <= cb.max.y + 1.6f;
        }

        private static Bounds RootBounds(Transform root)
        {
            Renderer[] rs = root.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return new Bounds(root.position, Vector3.one * 0.5f);
            Bounds b = rs[0].bounds;
            foreach (Renderer r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        /// <summary>빈 박스: 다른 빈 박스들 옆 빈자리로</summary>
        private static string RelocateEmptyBox(DeadLetter.Mail.Day2EmptyBox box, Bounds cb)
        {
            Bounds own = RootBounds(box.transform);
            foreach (var other in FindObjectsByType<DeadLetter.Mail.Day2EmptyBox>(FindObjectsSortMode.None))
            {
                if (other == box) continue;
                Bounds ob = RootBounds(other.transform);
                if (OverConveyor(ob, cb)) continue;
                Vector3 right = other.transform.right; right.y = 0f; right.Normalize();
                Vector3 fwd = other.transform.forward; fwd.y = 0f; fwd.Normalize();
                float step = Mathf.Max(own.size.x, own.size.z) * 1.1f;
                foreach (Vector3 dir in new[] { right, -right, fwd, -fwd })
                    for (int k = 1; k <= 4; k++)
                    {
                        Vector3 bottom = new Vector3(ob.center.x, ob.min.y, ob.center.z) + dir * step * k;
                        if (!Free(box.transform, bottom, own)) continue;
                        Vector3 delta = bottom - new Vector3(own.center.x, own.min.y, own.center.z);
                        box.transform.position += delta;
                        box.transform.rotation = other.transform.rotation;
                        return $"{box.name}(빈 박스): 컨베이어 위 → '{other.name}' 옆으로 옮김";
                    }
            }
            return $"{box.name}(빈 박스): 옮길 자리를 못 찾아 그대로";
        }

        /// <summary>포장 박스: 포장대 위 가운데로</summary>
        private static string RelocatePackedBox(DeadLetter.Mail.Day2PackedBox box)
        {
            var station = FindAnyObjectByType<DeadLetter.Mail.Day2PackingStation>(FindObjectsInactive.Include);
            if (station == null) return $"{box.name}(포장 박스): 포장대를 못 찾아 그대로";
            Bounds own = RootBounds(box.transform);
            Vector3 top = station.transform.position;
            if (Physics.Raycast(top + Vector3.up * 1.5f, Vector3.down, out RaycastHit hit, 3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                top = hit.point;
            Vector3 delta = top + Vector3.up * 0.01f - new Vector3(own.center.x, own.min.y, own.center.z);
            box.transform.position += delta;
            return $"{box.name}(포장 박스): 컨베이어 위 → 포장대 위로 옮김";
        }

        private static bool Free(Transform self, Vector3 bottomCenter, Bounds size)
        {
            Vector3 c = bottomCenter + Vector3.up * (size.extents.y + 0.02f);
            foreach (Collider col in Physics.OverlapBox(c, size.extents * 0.9f, Quaternion.identity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                if (!col.transform.IsChildOf(self) && !(col is CharacterController)) return false;
            // 바닥이 있어야 함
            return Physics.Raycast(c, Vector3.down, size.extents.y + 0.3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        }
    }

    /// <summary>
    /// (v147) 복도를 걸을 때 창구 문 옆으로 창구 방 조명이 새어 나와 깜빡이던 것.
    /// 창구 조명(그림자 있는 주 조명 + 그림자 없는 보조광)이 벽을 넘어 복도까지 닿는데,
    /// 그림자는 거리에 따라 꺼졌다 켜졌다 해서 걸을 때 문 옆으로 빛이 새는 것처럼 깜빡였음.
    /// → 문이 닫혀 있고 플레이어가 복도 쪽에 있으면 그 방 조명을 끔 (문이 열리거나 방 안에 들어가면 다시 켬).
    /// </summary>
    public sealed class RoomLightGuard : MonoBehaviour
    {
        private DeadLetter.Interaction.HingedDoor door;
        private readonly List<Light> lights = new();
        private Vector3 doorPos, roomDir;
        private Transform player;
        private bool lit = true;
        private GameObject backing;   // (v151) 문 뒤 검은 판

        public static bool Setup(string doorPrefix, string lightPrefix)
        {
            HingedDoor found = null;
            foreach (HingedDoor d in FindObjectsByType<HingedDoor>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                for (Transform t = d.transform; t != null; t = t.parent)
                    if (t.name.StartsWith(doorPrefix)) { found = d; break; }
                if (found != null) break;
            }
            var ls = new List<Light>();
            foreach (Light l in FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (l.name.StartsWith(lightPrefix) && l.type != LightType.Directional) ls.Add(l);
            if (found == null || ls.Count == 0) return false;
            var go = new GameObject("Room Light Guard (" + lightPrefix + ")");
            var g = go.AddComponent<RoomLightGuard>();
            g.door = found;
            g.lights.AddRange(ls);
            Vector3 c = Vector3.zero;
            foreach (Light l in ls) c += l.transform.position;
            c /= ls.Count;
            // 문 위치: 문 경첩 기준이면 한쪽으로 치우치므로 문짝(렌더러) 가운데
            Bounds db = new(found.transform.position, Vector3.zero);
            foreach (Renderer r in found.GetComponentsInChildren<Renderer>()) db.Encapsulate(r.bounds);
            g.doorPos = db.center;
            Vector3 dir = c - g.doorPos; dir.y = 0f;
            g.roomDir = dir.sqrMagnitude > 0.001f ? dir.normalized : Vector3.back;
            g.MakeBacking(db);
            Debug.Log($"[RoomLightGuard] '{lightPrefix}' 조명 {ls.Count}개, 문 '{found.name}' 기준으로 복도 쪽에서는 끔");
            return true;
        }

        private void LateUpdate()
        {
            if (door == null) { Destroy(gameObject); return; }
            if (player == null)
            {
                var fpc = FindAnyObjectByType<DeadLetter.Player.FirstPersonController>();
                if (fpc == null) return;
                player = fpc.transform;
            }
            Vector3 to = player.position - doorPos; to.y = 0f;
            bool roomSide = Vector3.Dot(to, roomDir) > -0.25f;   // 문턱 25cm 앞부터는 방 쪽으로 봄
            bool want = roomSide || door.IsOpenOrMoving;
            if (want == lit) return;
            lit = want;
            foreach (Light l in lights) if (l != null) l.enabled = want;
            if (backing != null) backing.SetActive(!want);
        }

        /// <summary>
        /// (v151) 걸을 때 창구 문 옆에 가는 밝은 세로줄이 깜빡이던 것: 문짝과 문틀 사이 아주 가는 틈으로
        /// 창구 방 안(밝은 면)이 보였다 안 보였다 함. → 복도 쪽에서 문이 닫혀 있을 때 문 바로 뒤(방 쪽)에
        /// 문틀보다 조금 큰 검은 판을 세워 틈으로 보이는 것을 검게 막음. 문이 열리거나 방 안에 있으면 치움.
        /// </summary>
        private void MakeBacking(Bounds leaf)
        {
            backing = GameObject.CreatePrimitive(PrimitiveType.Cube);
            backing.name = "Counter Door Gap Backing";
            Destroy(backing.GetComponent<Collider>());
            bool alongX = leaf.size.x >= leaf.size.z;          // 문짝이 넓은 방향 = 벽 방향
            float thick = alongX ? leaf.size.z : leaf.size.x;
            float wide = (alongX ? leaf.size.x : leaf.size.z) + 0.5f;
            float floorY = leaf.min.y - 0.25f;
            float h = leaf.size.y + 0.6f;
            Vector3 pos = doorPos + roomDir * (thick * 0.5f + 0.06f);
            pos.y = floorY + h * 0.5f;
            backing.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(roomDir, Vector3.up));
            backing.transform.localScale = new Vector3(wide, h, 0.02f);
            Shader sh = Shader.Find("DeadLetter/FlatDark");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            var mat = new Material(sh);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.black);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.black);
            if (mat.HasProperty("_SelfBrightness")) mat.SetFloat("_SelfBrightness", 0f);
            var mr = backing.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            backing.SetActive(false);
        }

        private void OnDestroy()
        {
            foreach (Light l in lights) if (l != null) l.enabled = true;
        }
    }
}
