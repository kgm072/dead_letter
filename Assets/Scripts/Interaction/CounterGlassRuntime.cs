using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace DeadLetter.Interaction
{
    /// <summary>
    /// 창구 유리 차단막을 게임이 시작될 때마다 직접 만든다 (씬 설정이 어떻게 되어 있든 항상 생김).
    ///  - 창구 책상의 손님 쪽 끝 바로 앞, 방 벽에서 벽까지, 바닥에서 천장까지
    ///  - 플레이어 몸은 막고(Default 층 충돌), 바라보고 상호작용(손님·물품)은 유리를 통과
    ///  - 조명과 상관없이 보이는 반투명 유리 + 비스듬한 빛 반사 무늬
    /// 콘솔에 [CounterGlass] 로 위치·크기를 남긴다.
    /// </summary>
    public static class CounterGlassRuntime
    {
        public const string GlassName = "Counter Glass Wall";
        private const string BuiltName = "Counter Glass Wall (Runtime)";
        private static bool warned;

        /// <summary>창구가 보이는 상태면 유리를 만들고 true. 아직 창구가 꺼져 있으면(메인 메뉴 등) false.</summary>
        public static bool Build()
        {
            MeshRenderer desk = FindDesk();
            if (desk == null) return false;   // 창구가 아직 안 보임 → 나중에 다시

            // 예전에 씬에 만들어 둔 유리는 지우고 새로 만든다 (위치·재질이 어긋나 있을 수 있음)
            foreach (Transform t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (t != null && (t.name == GlassName || t.name == BuiltName))
                {
                    t.name = "Old Counter Glass (removed)";
                    Object.Destroy(t.gameObject);
                }

            Bounds d = desk.bounds;
            Transform wait = FindByName("Counter Waiting Point");
            Transform ext = FindByName("Counter Exterior Door Pivot");
            Transform customerSide = wait != null ? wait : ext;
            if (customerSide == null)
            {
                if (!warned) Debug.LogWarning("[CounterGlass] 손님 자리(Counter Waiting Point)를 찾지 못해 유리를 만들지 못했습니다.");
                warned = true;
                return true;
            }

            Vector3 to = customerSide.position - d.center; to.y = 0f;
            bool alongX = Mathf.Abs(to.x) > Mathf.Abs(to.z);
            float sign = alongX ? Mathf.Sign(to.x) : Mathf.Sign(to.z);
            Vector3 axis = alongX ? new Vector3(sign, 0f, 0f) : new Vector3(0f, 0f, sign);
            Vector3 side = Vector3.Cross(Vector3.up, axis).normalized;

            // 유리면: 책상 손님 쪽 끝 + 3cm, 단 손님 서는 자리보다 30cm 이상 앞
            float plane = (alongX ? (sign > 0 ? d.max.x : d.min.x) : (sign > 0 ? d.max.z : d.min.z)) + sign * 0.03f;
            if (wait != null)
            {
                float w = alongX ? wait.position.x : wait.position.z;
                if (sign * (w - plane) < 0.3f) plane = w - sign * 0.3f;
            }

            float floorY = d.min.y;
            Vector3 mid = new(d.center.x, floorY + 1.9f, d.center.z);
            if (alongX) mid.x = plane; else mid.z = plane;

            // 좌우 벽·천장까지 거리 (보이지 않는 벽 충돌 포함)
            float left = WallDistance(mid, -side, d.extents.magnitude + 0.5f);
            float right = WallDistance(mid, side, d.extents.magnitude + 0.5f);
            // 눈에 보이는 방 벽(창구 모델)까지 거리 — 충돌 벽보다 멀리 있으면 가벽을 거기까지 늘려야 틈이 안 생김
            float visLeft = VisualWallDistance(mid, -side), visRight = VisualWallDistance(mid, side);
            float ceil = Physics.Raycast(new Vector3(mid.x, floorY + 0.5f, mid.z), Vector3.up, out RaycastHit up, 8f,
                                         Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && !IsGlass(up.collider)
                ? up.point.y : floorY + 3f;
            if (ceil - floorY < 2.2f) ceil = floorY + 3f;

            float width = left + right, height = ceil - floorY;
            Vector3 center = mid + side * ((right - left) * 0.5f);
            center.y = (floorY + ceil) * 0.5f;

            var root = new GameObject(BuiltName) { layer = 0 };
            root.transform.SetPositionAndRotation(center, Quaternion.LookRotation(axis, Vector3.up));
            var box = root.AddComponent<BoxCollider>();   // 몸은 막음
            box.size = new Vector3(width, height, 0.12f);
            root.AddComponent<GlassInteractionPassthrough>();

            // 책상 위에 붙은 반타원 구멍 (은행 창구처럼 물품을 주고받는 틈)
            float holeX = Vector3.Dot(d.center - center, side);                   // 책상 가운데
            float deskHalf = Mathf.Abs(Vector3.Dot(d.extents, new Vector3(Mathf.Abs(side.x), 0f, Mathf.Abs(side.z))));
            // 책상 윗면: 유리 바로 안쪽(직원 쪽)에서 아래로 쏴서 실제 책상 판을 찾음 (책상 모델 범위 맨 위는 칸막이 등이 섞여 너무 높음)
            float deskTopY = FindDeskTop(center + side * holeX - axis * 0.18f, floorY, d, desk);
            float deskTop = deskTopY - center.y;                                  // 유리 기준 책상 윗면 높이
            float holeA = Mathf.Clamp(deskHalf * 0.8f, 0.3f, 0.45f);               // 반폭 (더 크게)
            float holeB;                                                           // 완벽한 반원: 높이 = 반지름

            // 유리는 책상 폭만, 그 좌우는 창구 벽과 같은 천 무늬 가벽으로 막음
            float glassW = Mathf.Min(width, deskHalf * 2f + 0.12f);
            float glassX = Mathf.Clamp(holeX, -width * 0.5f + glassW * 0.5f, width * 0.5f - glassW * 0.5f);
            holeA = Mathf.Max(0.15f, Mathf.Min(holeA, glassW * 0.5f - 0.06f));   // 구멍이 유리보다 넓어지지 않게
            holeB = holeA;                                                         // 반원 (가로 반폭 = 높이)
            // 가벽 끝은 보이는 벽 속까지 확 늘림 (못 재면 35cm 더)
            float extL = (visLeft > 0f ? Mathf.Max(0f, visLeft - left) : 0.25f) + 0.12f;
            float extR = (visRight > 0f ? Mathf.Max(0f, visRight - right) : 0.25f) + 0.12f;
            AddPartition(root.transform, -width * 0.5f - extL, glassX - glassW * 0.5f, height);
            AddPartition(root.transform, glassX + glassW * 0.5f, width * 0.5f + extR, height);

            var pane = new GameObject("Glass Pane") { layer = 0 };
            pane.transform.SetParent(root.transform, false);
            pane.transform.localPosition = new Vector3(glassX, 0f, 0f);
            pane.AddComponent<MeshFilter>().sharedMesh = GlassMeshWithHole(glassW, height, holeX - glassX, deskTop, holeA, holeB);
            var pr = pane.AddComponent<MeshRenderer>();
            pr.sharedMaterial = GlassMaterial();
            pr.shadowCastingMode = ShadowCastingMode.Off;
            pr.receiveShadows = false;

            // 구멍 테두리(금속) + 유리 아래를 지나가는 얕은 받침
            var rim = new GameObject("Glass Hole Rim") { layer = 0 };
            rim.transform.SetParent(root.transform, false);
            rim.AddComponent<MeshFilter>().sharedMesh = RimMesh(holeX, deskTop, holeA, holeB, 0.022f);
            var rr = rim.AddComponent<MeshRenderer>();
            rr.sharedMaterial = MetalMaterial();
            rr.shadowCastingMode = ShadowCastingMode.Off;
            var tray = GameObject.CreatePrimitive(PrimitiveType.Cube);
            tray.name = "Glass Hole Tray";
            Object.Destroy(tray.GetComponent<Collider>());
            tray.transform.SetParent(root.transform, false);
            tray.transform.localPosition = new Vector3(holeX, deskTop + 0.004f, 0f);
            tray.transform.localScale = new Vector3(holeA * 2f + 0.04f, 0.008f, 0.32f);
            tray.GetComponent<MeshRenderer>().sharedMaterial = MetalMaterial();

            Debug.Log($"[CounterGlass] 창구 유리 생성: 가운데 ({center.x:F2}, {center.y:F2}, {center.z:F2}), 폭 {width:F2}m, 높이 {height:F2}m, 손님 쪽 {axis}");
            return true;
        }

        public static bool Exists()
        {
            foreach (Transform t in Object.FindObjectsByType<Transform>(FindObjectsSortMode.None))
                if (t.name == BuiltName) return true;
            return false;
        }

        /// <summary>창구 방 모델(보이는 벽)까지 거리. 못 재면 -1</summary>
        private static float VisualWallDistance(Vector3 from, Vector3 dir)
        {
            var temp = new System.Collections.Generic.List<MeshCollider>();
            foreach (MeshFilter mf in Object.FindObjectsByType<MeshFilter>(FindObjectsSortMode.None))
                if (mf.name == "창구" && mf.sharedMesh != null && mf.GetComponent<Collider>() == null)
                {
                    try { var mc = mf.gameObject.AddComponent<MeshCollider>(); mc.sharedMesh = mf.sharedMesh; temp.Add(mc); }
                    catch (System.Exception) { }
                }
            if (temp.Count == 0) return -1f;
            Physics.SyncTransforms();
            float best = -1f;
            foreach (RaycastHit h in Physics.RaycastAll(from, dir, 12f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                if (temp.Contains(h.collider as MeshCollider) && (best < 0f || h.distance < best)) best = h.distance;
            foreach (MeshCollider mc in temp) if (mc != null) Object.DestroyImmediate(mc);
            return best;
        }

        private static float WallDistance(Vector3 from, Vector3 dir, float fallback)
        {
            RaycastHit[] hits = Physics.RaycastAll(from, dir, 12f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            foreach (RaycastHit h in hits)
            {
                if (IsGlass(h.collider) || h.collider is CharacterController) continue;
                // 벽처럼 큰 것만 (작은 소품·책상은 무시)
                Bounds b = h.collider.bounds;
                if (b.size.y < 1.8f) continue;
                if (h.distance < best) best = h.distance;
            }
            return best < float.MaxValue ? Mathf.Max(0.5f, best - 0.01f) : Mathf.Max(fallback, 2f);
        }

        private static bool IsGlass(Collider c) => c != null && c.transform.root.name.Contains("Glass");

        private static MeshRenderer FindDesk()
        {
            MeshRenderer r = SceneNameUtil.FindCounterDesk();
            if (r != null && !loggedDesk) { Debug.Log($"[CounterGlass] 창구 책상: '{r.name}'"); loggedDesk = true; }
            return r;
        }
        private static bool loggedDesk;

        private static Transform FindByName(string name)
        {
            foreach (Transform t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (t.name == name) return t;
            return null;
        }

        /// <summary>유리판 (가로 w, 세로 h, 가운데 기준) — 아래쪽 책상 위에 반타원 구멍</summary>
        private static Mesh GlassMeshWithHole(float w, float h, float hx, float baseY, float a, float b)
        {
            var v = new System.Collections.Generic.List<Vector3>();
            var tris = new System.Collections.Generic.List<int>();
            float x0 = -w * 0.5f, x1 = w * 0.5f, y0 = -h * 0.5f, y1 = h * 0.5f;
            baseY = Mathf.Clamp(baseY, y0 + 0.05f, y1 - b - 0.05f);
            hx = Mathf.Clamp(hx, x0 + a + 0.05f, x1 - a - 0.05f);
            void Quad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3)   // 왼아래, 오른아래, 오른위, 왼위
            {
                int i = v.Count;
                v.Add(p0); v.Add(p1); v.Add(p2); v.Add(p3);
                tris.Add(i); tris.Add(i + 2); tris.Add(i + 1);
                tris.Add(i); tris.Add(i + 3); tris.Add(i + 2);
            }
            // 책상 윗면 아래: 통째로
            Quad(new(x0, y0, 0), new(x1, y0, 0), new(x1, baseY, 0), new(x0, baseY, 0));
            // 구멍 왼쪽·오른쪽
            Quad(new(x0, baseY, 0), new(hx - a, baseY, 0), new(hx - a, y1, 0), new(x0, y1, 0));
            Quad(new(hx + a, baseY, 0), new(x1, baseY, 0), new(x1, y1, 0), new(hx + a, y1, 0));
            // 구멍 위: 반타원 곡선에서 천장까지 세로 띠
            const int n = 28;
            for (int i = 0; i < n; i++)
            {
                float ta = Mathf.PI * (1f - (float)i / n), tb = Mathf.PI * (1f - (float)(i + 1) / n);
                Vector3 pa = new(hx + Mathf.Cos(ta) * a, baseY + Mathf.Sin(ta) * b, 0);
                Vector3 pb = new(hx + Mathf.Cos(tb) * a, baseY + Mathf.Sin(tb) * b, 0);
                Quad(pa, pb, new(pb.x, y1, 0), new(pa.x, y1, 0));
            }
            var uv = new Vector2[v.Count];
            for (int i = 0; i < v.Count; i++) uv[i] = new Vector2((v[i].x - x0) / w, (v[i].y - y0) / h);
            var mesh = new Mesh { name = "Counter Glass (hole)" };
            mesh.SetVertices(v);
            mesh.SetTriangles(tris, 0);
            mesh.uv = uv;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>구멍 둘레 금속 테 (두께 t, 유리 앞뒤로 조금 튀어나옴)</summary>
        private static Mesh RimMesh(float hx, float baseY, float a, float b, float t)
        {
            var v = new System.Collections.Generic.List<Vector3>();
            var tris = new System.Collections.Generic.List<int>();
            const int n = 28;
            foreach (float z in new[] { -0.012f, 0.012f })
            {
                int start = v.Count;
                for (int i = 0; i <= n; i++)
                {
                    float ang = Mathf.PI * (1f - (float)i / n);
                    v.Add(new Vector3(hx + Mathf.Cos(ang) * a, baseY + Mathf.Sin(ang) * b, z));
                    v.Add(new Vector3(hx + Mathf.Cos(ang) * (a + t), baseY + Mathf.Sin(ang) * (b + t), z));
                }
                for (int i = 0; i < n; i++)
                {
                    int k = start + i * 2;
                    tris.Add(k); tris.Add(k + 1); tris.Add(k + 2);
                    tris.Add(k + 1); tris.Add(k + 3); tris.Add(k + 2);
                }
            }
            var mesh = new Mesh { name = "Counter Glass Rim" };
            mesh.SetVertices(v);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>책상 판 높이 (월드 y). 못 찾으면 바닥 + 0.76m</summary>
        private static float FindDeskTop(Vector3 at, float floorY, Bounds desk, MeshRenderer deskRenderer)
        {
            // 보이는 책상 모델에 잠깐 충돌체를 붙여서 실제 판 높이를 잼 (충돌 상자와 모델 높이가 다를 수 있음)
            MeshCollider temp = null;
            if (deskRenderer != null && deskRenderer.GetComponent<Collider>() == null &&
                deskRenderer.TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null)
            {
                try { temp = deskRenderer.gameObject.AddComponent<MeshCollider>(); temp.sharedMesh = mf.sharedMesh; Physics.SyncTransforms(); }
                catch (System.Exception) { temp = null; }
            }
            try { return FindDeskTopInner(at, floorY, desk); }
            finally { if (temp != null) Object.DestroyImmediate(temp); }
        }

        private static float FindDeskTopInner(Vector3 at, float floorY, Bounds desk)
        {
            float best = float.MinValue;
            foreach (Vector3 off in new[] { Vector3.zero, Vector3.left * 0.15f, Vector3.right * 0.15f, Vector3.forward * 0.15f, Vector3.back * 0.15f })
            {
                Vector3 from = new(at.x + off.x, floorY + 1.25f, at.z + off.z);
                RaycastHit[] hits = Physics.RaycastAll(from, Vector3.down, 1.2f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                System.Array.Sort(hits, (x, y) => x.distance.CompareTo(y.distance));
                foreach (RaycastHit h in hits)
                {
                    if (IsGlass(h.collider) || h.collider is CharacterController) continue;
                    float hy = h.point.y;
                    if (hy > floorY + 0.5f && hy < floorY + 1.15f && h.normal.y > 0.7f) best = Mathf.Max(best, hy);
                    break;
                }
            }
            if (best > float.MinValue) return best;
            // 충돌체가 없으면: 책상 모델 범위 맨 위가 적당한 높이일 때만 쓰고, 아니면 보통 책상 높이
            return desk.max.y - floorY < 1.1f ? desk.max.y : floorY + 0.76f;
        }

        /// <summary>유리 옆 가벽 한 칸 (x0~x1, 유리 기준 좌표). 창구 벽과 같은 텍스처</summary>
        private static void AddPartition(Transform root, float x0, float x1, float height)
        {
            float w = x1 - x0;
            if (w < 0.04f) return;
            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.name = "Counter Side Partition";
            Object.Destroy(wall.GetComponent<Collider>());   // 몸 막기는 유리 쪽 충돌 상자가 전체 폭으로 함
            wall.transform.SetParent(root, false);
            wall.transform.localPosition = new Vector3((x0 + x1) * 0.5f, 0f, 0f);
            // 틈 없게: 옆 벽 속으로 6cm, 바닥·천장 속으로 30cm씩 더 들어가게 (넘친 부분은 벽·바닥·천장이 가림)
            wall.transform.localScale = new Vector3(w, height + 0.6f, 0.1f);   // 양끝 늘림은 부르는 쪽에서 함
            var r = wall.GetComponent<MeshRenderer>();
            r.sharedMaterial = PartitionMaterial(w, height);
        }

        private static Material PartitionMaterial(float w, float h)
        {
            // 창구 방 텍스처(창구_Room)에서 베이지 천 벽 부분만 잘라 씀 → 실제 벽과 같은 무늬
            Texture tex = null;
            Material src = null;
            foreach (Transform t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (t.name == "창구" && t.TryGetComponent(out Renderer rr) && rr.sharedMaterial != null)
                {
                    src = rr.sharedMaterial;
                    tex = src.HasProperty("_BaseMap") ? src.GetTexture("_BaseMap") : src.mainTexture;
                    if (tex != null) break;
                }
            Material m = src != null ? new Material(src) : new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
            m.name = "Counter Partition (Runtime)";
            if (tex != null)
            {
                // 천 벽 영역: 텍스처 가로 5~60%, 세로 40~66% (UV, 아래가 0)
                Vector2 scale = new(0.55f * Mathf.Clamp(w / 4f, 0.15f, 1f), 0.26f);
                Vector2 offset = new(0.05f, 0.40f);
                if (m.HasProperty("_BaseMap")) { m.SetTexture("_BaseMap", tex); m.SetTextureScale("_BaseMap", scale); m.SetTextureOffset("_BaseMap", offset); }
                m.mainTexture = tex;
                m.mainTextureScale = scale;
                m.mainTextureOffset = offset;
            }
            else
            {
                Color c = new(0.82f, 0.77f, 0.7f, 1f);
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
                m.color = c;
            }
            return m;
        }

        private static Material metal;
        private static Material MetalMaterial()
        {
            if (metal != null) return metal;
            // (v127) 빌드에서 분홍색으로 깨지던 것: 빌드에 'URP/Unlit' 셰이더가 안 들어가면
            //        예전 대체 셰이더 'Unlit/Color'(URP 에서 못 그림 → 분홍)가 쓰였음
            //        → 게임 전체가 쓰는 DeadLetter/FlatDark 를 먼저, 그다음 URP/Unlit, 마지막은 항상 들어 있는 Sprites/Default
            Shader sh = Shader.Find("DeadLetter/FlatDark");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            metal = new Material(sh) { name = "Counter Glass Rim (Runtime)" };
            Color c = new(0.22f, 0.22f, 0.21f, 1f);
            if (metal.HasProperty("_BaseMap")) metal.SetTexture("_BaseMap", Texture2D.whiteTexture);
            if (metal.HasProperty("_BaseColor")) metal.SetColor("_BaseColor", c);
            if (metal.HasProperty("_Color")) metal.SetColor("_Color", c);
            if (metal.HasProperty("_Cull")) metal.SetFloat("_Cull", 0f);
            if (metal.HasProperty("_SelfBrightness")) metal.SetFloat("_SelfBrightness", 0.35f);   // 너무 까맣지 않게
            Debug.Log($"[CounterGlass] 구멍 테두리 셰이더: {sh.name}");
            return metal;
        }

        private static Material cached;

        private static Material GlassMaterial()
        {
            if (cached != null) return cached;
            Texture2D tex = Resources.Load<Texture2D>("DeadLetter/CounterGlass_Streaks");
            Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
            Material m;
            if (sh != null)
            {
                m = new Material(sh);
                m.SetFloat("_Surface", 1f);
                m.SetFloat("_Blend", 0f);
                m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                m.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_ZWrite", 0f);
                m.SetFloat("_Cull", 0f);
                m.SetFloat("_AlphaClip", 0f);
                m.SetOverrideTag("RenderType", "Transparent");
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                if (tex != null) m.SetTexture("_BaseMap", tex);
                m.SetColor("_BaseColor", tex != null ? new Color(1f, 1f, 1f, 1.5f) : new Color(0.6f, 0.72f, 0.78f, 0.22f));
            }
            else
            {
                // URP 셰이더가 없으면 투명 스프라이트 셰이더로 (항상 들어 있음)
                m = new Material(Shader.Find("Sprites/Default"));
                if (tex != null) m.mainTexture = tex;
                m.color = new Color(1f, 1f, 1f, 1f);
            }
            m.renderQueue = (int)RenderQueue.Transparent;
            m.name = "Counter Glass (Runtime)";
            cached = m;
            return m;
        }
    }
}
