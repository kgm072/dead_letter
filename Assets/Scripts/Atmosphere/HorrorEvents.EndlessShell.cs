using System.Collections.Generic;
using UnityEngine;

namespace DeadLetter.Atmosphere
{
    /// <summary>
    /// 끝없는 복도: 돌입하는 동안 지금 복도 안쪽을 '1m 마다 똑같이 반복되는 복도 껍데기'로 덮는다.
    /// 바닥·벽·천장 무늬가 1m 단위로 반복되고, 등·소품은 잠시 숨기고, 빛은 플레이어를 따라다니므로
    /// 정수 m 만큼 뒤로 옮겨도 화면이 픽셀 단위로 같아서 순간이동이 보이지 않는다.
    /// </summary>
    public sealed partial class HorrorEvents
    {
        private readonly List<Renderer> endlessHidden = new();
        [Tooltip("복도 모델의 실제 천장 높이 (편집기 자동 설정이 채움). 반복 복도 천장을 여기에 맞춘다")]
        [SerializeField] private float endlessVisualCeilingY = -999f;
        private static Material shellLampMat, shellHousingMat;
        public void SetVisualCeiling(float y) => endlessVisualCeilingY = y;
        private static Material shellWallMat, shellFloorMat, shellCeilMat;

        private void DestroyEndlessScenery()
        {
            if (endlessVoid != null) Destroy(endlessVoid);
            endlessVoid = null;
            foreach (Renderer r in endlessHidden)
                if (r != null) r.enabled = true;
            endlessHidden.Clear();
        }

        private void CreateCorridorShell()
        {
            if (endlessVoid == null) return;
            Vector3 up = Vector3.up;
            Vector3 perp = Vector3.Cross(up, endlessAxis).normalized;   // 복도 가로 방향
            Transform cam = Camera.main != null ? Camera.main.transform : player.transform;
            Vector3 eye = cam.position;
            float sNow = Vector3.Dot(new Vector3(eye.x - hub.x, 0f, eye.z - hub.z), endlessAxis);

            // 실제 벽·바닥·천장 위치를 재서 그 바로 안쪽에 껍데기를 만든다
            float left = corridorHalfWidth * 1.3f, right = corridorHalfWidth * 1.3f, floorY = player.transform.position.y - 1f, ceilY = eye.y + 1.5f;
            bool gotFloor = false, gotCeil = false;
            foreach (float off in new[] { 0f, -1.2f, 1.2f, -2.4f, 2.4f })
            {
                float sa = Mathf.Clamp(sNow + off, endlessLo, endlessHi);
                Vector3 o = hub + endlessAxis * sa;
                o.y = eye.y;
                // 가로: 옆 복도 중심선 기준 (플레이어가 한쪽에 붙어 있어도 정확히)
                Vector3 c = o + perp * Vector3.Dot(eye - o, perp);
                // (v113) 플레이어 몸(캐릭터 충돌체)은 무시 — 눈에서 아래로 쏜 광선이 내 몸에 맞아
                //        바닥이 눈 바로 아래에 생겨 '바퀴벌레 시야'처럼 낮아 보이던 원인
                if (ShellRay(c, perp, 6f, out RaycastHit h)) right = Mathf.Min(right, h.distance + Vector3.Dot(c - o, perp));
                if (ShellRay(c, -perp, 6f, out h)) left = Mathf.Min(left, h.distance - Vector3.Dot(c - o, perp));
                if (ShellRay(c, -up, 4f, out h)) { floorY = gotFloor ? Mathf.Max(floorY, h.point.y) : h.point.y; gotFloor = true; }
                if (ShellRay(c, up, 6f, out h)) { ceilY = gotCeil ? Mathf.Min(ceilY, h.point.y) : h.point.y; gotCeil = true; }
            }
            // 바닥이 발보다 높게 잡히면(혹시 다른 물체에 맞음) 발 높이로
            if (playerController != null) floorY = Mathf.Min(floorY, playerController.bounds.min.y + 0.05f);
            left = Mathf.Clamp(left, 0.6f, corridorHalfWidth * 1.5f) - 0.03f;
            right = Mathf.Clamp(right, 0.6f, corridorHalfWidth * 1.5f) - 0.03f;
            floorY += 0.015f;
            if (endlessVisualCeilingY > floorY + 2f && endlessVisualCeilingY < floorY + 5f) ceilY = endlessVisualCeilingY;   // 보이던 복도 천장 높이 그대로
            ceilY = Mathf.Max(ceilY - 0.02f, floorY + 2.2f);

            float a0 = endlessLo - 0.2f, a1 = endlessHi + 0.2f;
            Vector3 Pt(float a, float lat, float y) { Vector3 p = hub + endlessAxis * a + perp * lat; p.y = y; return p; }

            EnsureShellMaterials();
            // 바닥: u = 복도 방향 m, v = 가로 m
            AddShellPart("Shell Floor", shellFloorMat,
                Pt(a0, -left, floorY), Pt(a1, -left, floorY), Pt(a1, right, floorY), Pt(a0, right, floorY),
                new Vector2(a0, -left), new Vector2(a1, -left), new Vector2(a1, right), new Vector2(a0, right), up);
            AddShellPart("Shell Ceiling", shellCeilMat,
                Pt(a0, -left, ceilY), Pt(a0, right, ceilY), Pt(a1, right, ceilY), Pt(a1, -left, ceilY),
                new Vector2(a0, -left), new Vector2(a0, right), new Vector2(a1, right), new Vector2(a1, -left), -up);
            // 벽: u = 복도 방향 m, v = 높이 m
            AddShellPart("Shell Wall R", shellWallMat,
                Pt(a0, right, floorY), Pt(a0, right, ceilY), Pt(a1, right, ceilY), Pt(a1, right, floorY),
                new Vector2(a0, 0f), new Vector2(a0, ceilY - floorY), new Vector2(a1, ceilY - floorY), new Vector2(a1, 0f), -perp);
            AddShellPart("Shell Wall L", shellWallMat,
                Pt(a0, -left, floorY), Pt(a1, -left, floorY), Pt(a1, -left, ceilY), Pt(a0, -left, ceilY),
                new Vector2(a0, 0f), new Vector2(a1, 0f), new Vector2(a1, ceilY - floorY), new Vector2(a0, ceilY - floorY), perp);

            // 천장 등: 되돌리는 거리의 약수 간격으로 → 옮겨져도 등 배치가 똑같음
            float loopLen = endlessLoopHi - endlessLoopLo;
            int count = Mathf.Max(1, Mathf.RoundToInt(loopLen / 3.2f));
            float spacing = loopLen / count;
            float latC = (right - left) * 0.5f;   // 복도 가로 가운데
            float first = endlessLoopLo - Mathf.Ceil((endlessLoopLo - (a0 + 0.4f)) / spacing) * spacing;
            for (float a = first; a <= a1 - 0.4f; a += spacing)
                AddShellLamp(Pt(a, latC, ceilY), perp);

            // 껍데기 구간에 걸친 진짜 복도·등·소품·문틀은 모두 잠시 숨김 → 보이는 건 반복 무늬 껍데기뿐
            //  (양 끝 너머는 검은 벽과 어둠이라 숨겨도 티가 나지 않음)
            var box = new Bounds(Pt(a0, -left, floorY), Vector3.zero);
            box.Encapsulate(Pt(a1, right, ceilY));
            box.Encapsulate(Pt(a0, right, floorY));
            box.Encapsulate(Pt(a1, -left, ceilY));
            box.Expand(new Vector3(0.6f, 0.4f, 0.6f));
            foreach (Renderer r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (!r.enabled || r.transform.IsChildOf(transform) || r.transform.IsChildOf(player.transform)) continue;
                if (r is ParticleSystemRenderer || r is SkinnedMeshRenderer) continue;
                if (!r.bounds.Intersects(box)) continue;
                r.enabled = false;
                endlessHidden.Add(r);
            }
        }

        /// <summary>플레이어 몸·트리거를 뺀 가장 가까운 충돌</summary>
        private bool ShellRay(Vector3 origin, Vector3 dir, float maxDist, out RaycastHit best)
        {
            best = default;
            float bd = float.MaxValue;
            foreach (RaycastHit h in Physics.RaycastAll(origin, dir, maxDist, ~0, QueryTriggerInteraction.Ignore))
            {
                if (h.collider is CharacterController) continue;
                if (player != null && h.collider.transform.IsChildOf(player.transform)) continue;
                if (h.distance < bd) { bd = h.distance; best = h; }
            }
            return bd < float.MaxValue;
        }

        private void AddShellLamp(Vector3 ceilingPoint, Vector3 perp)
        {
            EnsureLampMaterials();
            var root = new GameObject("Shell Lamp");
            root.transform.SetParent(endlessVoid.transform, false);
            root.transform.SetPositionAndRotation(ceilingPoint, Quaternion.LookRotation(endlessAxis, Vector3.up));
            // 천장에 딱 붙은 납작한 등 (어두운 테두리 + 빛나는 판)
            MakeBox(root.transform, "Housing", new Vector3(0f, -0.02f, 0f), new Vector3(0.34f, 0.04f, 1.1f), shellHousingMat);
            MakeBox(root.transform, "Panel", new Vector3(0f, -0.045f, 0f), new Vector3(0.26f, 0.012f, 1.0f), shellLampMat);
            var lg = new GameObject("Shell Lamp Light");
            lg.transform.SetParent(root.transform, false);
            lg.transform.localPosition = new Vector3(0f, -0.3f, 0f);
            Light l = lg.AddComponent<Light>();
            l.type = LightType.Point;
            l.range = 4.8f;
            l.intensity = 2.0f;   // 복도 가운데가 너무 밝다는 피드백 → 낮춤 (예전 3.2)
            l.color = new Color(1f, 0.93f, 0.82f);
            l.shadows = LightShadows.None;
        }

        private static void MakeBox(Transform parent, string name, Vector3 localPos, Vector3 size, Material mat)
        {
            GameObject g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.name = name;
            Object.Destroy(g.GetComponent<Collider>());
            g.transform.SetParent(parent, false);
            g.transform.localPosition = localPos;
            g.transform.localScale = size;
            var r = g.GetComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        private static void EnsureLampMaterials()
        {
            if (shellLampMat != null) return;
            Shader sh = Shader.Find("DeadLetter/FlatDark");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Lit");
            shellLampMat = new Material(sh) { name = "Endless Shell Lamp" };
            if (shellLampMat.HasProperty("_BaseColor")) shellLampMat.SetColor("_BaseColor", new Color(1f, 0.95f, 0.85f));
            if (shellLampMat.HasProperty("_SelfBrightness")) shellLampMat.SetFloat("_SelfBrightness", 1f);
            shellHousingMat = new Material(sh) { name = "Endless Shell Lamp Housing" };
            if (shellHousingMat.HasProperty("_BaseColor")) shellHousingMat.SetColor("_BaseColor", new Color(0.25f, 0.25f, 0.24f));
        }

        private void AddShellPart(string name, Material mat, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3,
            Vector2 u0, Vector2 u1, Vector2 u2, Vector2 u3, Vector3 normal)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(endlessVoid.transform, false);
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var m = new Mesh { name = name };
            m.SetVertices(new List<Vector3> { p0, p1, p2, p3 });
            m.SetUVs(0, new List<Vector2> { u0, u1, u2, u3 });
            m.SetNormals(new List<Vector3> { normal, normal, normal, normal });
            m.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
            m.RecalculateBounds();
            go.GetComponent<MeshFilter>().sharedMesh = m;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        // ---------- 1m 마다 반복되는 무늬 (끝이 이어지게 만든 텍스쳐) ----------

        private static void EnsureShellMaterials()
        {
            if (shellWallMat != null) return;
            Shader sh = Shader.Find("DeadLetter/FlatDark");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Lit");
            shellWallMat = MakeShellMat(sh, "Endless Shell Wall", MakeTileTexture(new Color(0.44f, 0.42f, 0.38f), 11, vertSeam: true, horizSeam: false, baseboard: false));
            shellFloorMat = MakeShellMat(sh, "Endless Shell Floor", MakeTileTexture(new Color(0.30f, 0.28f, 0.25f), 29, vertSeam: true, horizSeam: true, baseboard: false));
            shellCeilMat = MakeShellMat(sh, "Endless Shell Ceiling", MakeTileTexture(new Color(0.36f, 0.35f, 0.33f), 47, vertSeam: true, horizSeam: false, baseboard: false));
        }

        private static Material MakeShellMat(Shader sh, string name, Texture2D tex)
        {
            var m = new Material(sh) { name = name };
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.white);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
            if (m.HasProperty("_SelfBrightness")) m.SetFloat("_SelfBrightness", 0f);
            return m;
        }

        /// <summary>가로세로 1m(=텍스쳐 한 장)에 이음새 줄과 얼룩이 있는, 끝이 맞물리는 무늬</summary>
        private static Texture2D MakeTileTexture(Color baseCol, int seed, bool vertSeam, bool horizSeam, bool baseboard)
        {
            const int n = 256;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, anisoLevel = 4 };
            var px = new Color32[n * n];
            var rng = new System.Random(seed);
            // 끝이 이어지는 값 노이즈 (8칸 격자)
            const int g = 8;
            var grid = new float[g, g];
            for (int i = 0; i < g; i++) for (int j = 0; j < g; j++) grid[i, j] = (float)rng.NextDouble();
            float Noise(float x, float y)
            {
                int x0 = Mathf.FloorToInt(x) % g, y0 = Mathf.FloorToInt(y) % g;
                int x1 = (x0 + 1) % g, y1 = (y0 + 1) % g;
                float fx = x - Mathf.Floor(x), fy = y - Mathf.Floor(y);
                fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy);
                return Mathf.Lerp(Mathf.Lerp(grid[x0, y0], grid[x1, y0], fx), Mathf.Lerp(grid[x0, y1], grid[x1, y1], fx), fy);
            }
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = x / (float)n, v = y / (float)n;
                float k = 0.86f + 0.14f * Noise(u * g, v * g) + 0.06f * (Noise(u * g * 2f % g + 3, v * g * 2f % g + 5) - 0.5f);
                k += (float)(rng.NextDouble() - 0.5) * 0.04f;   // 잔 얼룩
                if (vertSeam && (x < 2 || x >= n - 1)) k *= 0.55f;          // 1m 마다 세로 이음새
                if (horizSeam && (y < 2 || y >= n - 1)) k *= 0.55f;
                if (baseboard && v < 0.1f) k *= 0.7f;                       // 벽 아래 걸레받이 느낌
                Color c = baseCol * Mathf.Clamp(k, 0f, 1.2f);
                px[y * n + x] = new Color32((byte)(Mathf.Clamp01(c.r) * 255), (byte)(Mathf.Clamp01(c.g) * 255), (byte)(Mathf.Clamp01(c.b) * 255), 255);
            }
            tex.SetPixels32(px);
            tex.Apply(true, true);
            return tex;
        }
    }
}
