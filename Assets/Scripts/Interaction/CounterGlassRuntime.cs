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

            var pane = GameObject.CreatePrimitive(PrimitiveType.Quad);
            pane.name = "Glass Pane";
            Object.Destroy(pane.GetComponent<Collider>());
            pane.layer = 0;
            pane.transform.SetParent(root.transform, false);
            pane.transform.localScale = new Vector3(width, height, 1f);
            var pr = pane.GetComponent<MeshRenderer>();
            pr.sharedMaterial = GlassMaterial();
            pr.shadowCastingMode = ShadowCastingMode.Off;
            pr.receiveShadows = false;

            Debug.Log($"[CounterGlass] 창구 유리 생성: 가운데 ({center.x:F2}, {center.y:F2}, {center.z:F2}), 폭 {width:F2}m, 높이 {height:F2}m, 손님 쪽 {axis}");
            return true;
        }

        public static bool Exists()
        {
            foreach (Transform t in Object.FindObjectsByType<Transform>(FindObjectsSortMode.None))
                if (t.name == BuiltName) return true;
            return false;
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
