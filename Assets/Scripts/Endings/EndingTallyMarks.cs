using System.Collections.Generic;
using UnityEngine;

namespace DeadLetter.Endings
{
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class EndingTallyMarks : MonoBehaviour
    {
        [SerializeField, Range(10, 150)] private int normalCount = 48;
        [SerializeField, Range(100, 600)] private int trueCount = 240;
        private Mesh generated;
        public int NormalCount => normalCount;
        public int TrueCount => trueCount;

        // XY unit rectangle, +Z faces into the room.
        // 그림 2장 사용: 세로 긋기(tally_vertical) 4개 + 가로질러 긋기(tally_horizontal) 1개 = 한 묶음
        // submesh 0 = 세로 획, submesh 1 = 가로 획 (Resources/DeadLetter/Ending)
        public void Show(bool dense, float lastDiagonal = 1f)
        {
            if (generated == null) { generated = new Mesh { name = "Ending tally strokes (runtime)" }; GetComponent<MeshFilter>().sharedMesh = generated; }
            Build(generated, dense ? trueCount : normalCount, dense ? 1f : lastDiagonal);
            MeshRenderer mr = GetComponent<MeshRenderer>();
            Material[] mats = StrokeMaterials();
            if (mats != null) mr.sharedMaterials = mats;
            mr.enabled = true;
        }

        private static Material[] cachedMats;
        private static Material[] StrokeMaterials()
        {
            if (cachedMats != null && cachedMats[0] != null) return cachedMats;
            Texture2D v = Resources.Load<Texture2D>("DeadLetter/Ending/tally_vertical");
            Texture2D h = Resources.Load<Texture2D>("DeadLetter/Ending/tally_horizontal");
            if (v == null || h == null) return null;
            cachedMats = new[] { StrokeMaterial(v), StrokeMaterial(h) };
            return cachedMats;
        }

        private static Material StrokeMaterial(Texture2D tex)
        {
            tex.wrapMode = TextureWrapMode.Clamp;
            Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
            Material m;
            if (sh != null)
            {
                m = new Material(sh);
                m.SetFloat("_Surface", 1f);
                m.SetFloat("_Blend", 0f);
                m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_ZWrite", 0f);
                m.SetFloat("_Cull", 0f);
                m.SetOverrideTag("RenderType", "Transparent");
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.SetTexture("_BaseMap", tex);
                m.SetColor("_BaseColor", new Color(0.85f, 0.83f, 0.8f, 1f));
            }
            else
            {
                m = new Material(Shader.Find("Sprites/Default")) { mainTexture = tex };
            }
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            m.name = "Ending Tally Stroke (" + tex.name + ")";
            return m;
        }

        public static void Build(Mesh mesh, int count, float lastDiagonal)
        {
            count = Mathf.Clamp(count, 1, 600);
            int columns = Mathf.CeilToInt(Mathf.Sqrt(count * 1.25f));
            int rows = Mathf.CeilToInt((float)count / columns);
            var vertices = new List<Vector3>(); var uvs = new List<Vector2>();
            var vertTris = new List<int>(); var horizTris = new List<int>();
            for (int glyph = 0; glyph < count; glyph++)
            {
                Vector2 origin = new(-0.48f + (glyph % columns) * .96f / columns, -.46f + (glyph / columns) * .92f / rows);
                Vector2 size = new(.75f / columns, .65f / rows);
                for (int stroke = 0; stroke < 5; stroke++)
                {
                    float progress = stroke == 4 && glyph == count - 1 ? Mathf.Clamp01(lastDiagonal) : 1f;
                    if (progress <= 0) continue;
                    // 손으로 그은 듯 획마다 살짝 기울기·길이 차이
                    float jitter = Mathf.Sin(glyph * 12.9898f + stroke * 78.233f) * 0.5f;
                    Vector2 a = stroke < 4 ? new(size.x * (.12f + stroke * .25f), size.y * (0.02f + 0.03f * jitter)) : new(-size.x * .05f, size.y * .2f);
                    Vector2 b = stroke < 4 ? new(a.x + size.x * (.04f + .03f * jitter), size.y * (0.98f - 0.03f * jitter)) : new(size.x * 1.05f, size.y * .78f);
                    Vector2 end = Vector2.Lerp(a, b, progress);
                    Vector2 dir = (b - a).normalized;
                    Vector2 side = new Vector2(-dir.y, dir.x);
                    // 그림 굵기: 세로 획 = 높이의 약 15%, 가로 획 = 길이의 약 8%
                    float thick = stroke < 4 ? (b - a).magnitude * 0.146f : (b - a).magnitude * 0.077f;
                    Vector2 p = origin + a, q = origin + end;
                    Vector2 hs = side * thick * 0.5f;
                    int i = vertices.Count;
                    vertices.Add(p - hs); vertices.Add(p + hs); vertices.Add(q + hs); vertices.Add(q - hs);
                    if (stroke < 4)
                    {
                        // 세로 그림: v 가 길이 방향 (아래 0 → 위 progress)
                        uvs.Add(new Vector2(1f, 0f)); uvs.Add(new Vector2(0f, 0f)); uvs.Add(new Vector2(0f, progress)); uvs.Add(new Vector2(1f, progress));
                    }
                    else
                    {
                        // 가로 그림: u 가 길이 방향 (왼쪽 0 → 오른쪽 progress)
                        uvs.Add(new Vector2(0f, 0f)); uvs.Add(new Vector2(0f, 1f)); uvs.Add(new Vector2(progress, 1f)); uvs.Add(new Vector2(progress, 0f));
                    }
                    List<int> t = stroke < 4 ? vertTris : horizTris;
                    t.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
                }
            }
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(vertTris, 0);
            mesh.SetTriangles(horizTris, 1);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }
        private void OnDestroy() { if (generated != null) Destroy(generated); }
    }
}
