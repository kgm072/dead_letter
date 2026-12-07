// DEAD LETTER - 컷신용 장면 내보내기 (유니티 → 블렌더)
// 메뉴: Tools > DEAD LETTER > 컷신용 장면 내보내기 (블렌더)
// 게임을 플레이(Play)한 상태에서 누르면, 지금 보이는 맵·소품·유리·가벽을
// 위치·크기·텍스처 그대로 바탕화면\DeadLetter_CutsceneScene 폴더에 저장합니다.
//   scene.obj / scene.mtl / tex_*.png  → 블렌더가 불러오는 장면
//   scene.json                         → 조명·카메라 정보
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace DeadLetter.EditorTools
{
    public static class CutsceneSceneExporter
    {
        const int MaxTextureSize = 2048;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        [MenuItem("Tools/DEAD LETTER/컷신용 장면 내보내기 (블렌더)")]
        public static void Export()
        {
            string dir = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.DesktopDirectory), "DeadLetter_CutsceneScene");
            Directory.CreateDirectory(dir);
            foreach (var old in Directory.GetFiles(dir, "tex_*.png")) File.Delete(old);

            // 주인공(플레이어) 몸과 들고 있는 물건은 빼기
            var skipRoots = new List<Transform>();
            foreach (var cc in Object.FindObjectsByType<CharacterController>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                skipRoots.Add(cc.transform);
            if (Camera.main != null) skipRoots.Add(Camera.main.transform);

            var obj = new StringBuilder(1 << 20);
            var mtl = new StringBuilder();
            obj.AppendLine("# DEAD LETTER cutscene scene");
            obj.AppendLine("mtllib scene.mtl");

            var matNames = new Dictionary<string, string>();
            var texFiles = new Dictionary<int, string>();
            var objectNames = new List<string>();
            int vNext = 1, vtNext = 1, nNext = 1, count = 0;

            var renderers = Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            try
            {
                for (int r = 0; r < renderers.Length; r++)
                {
                    var mr = renderers[r];
                    if (r % 50 == 0)
                        EditorUtility.DisplayProgressBar("컷신용 장면 내보내기", mr.name, r / (float)renderers.Length);
                    if (!mr.enabled || !mr.gameObject.activeInHierarchy || mr.gameObject.layer == 5) continue;
                    if (IsUnder(mr.transform, skipRoots)) continue;
                    var mf = mr.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null) continue;
                    var mesh = mf.sharedMesh;
                    var mats = mr.sharedMaterials;

                    Vector3[] verts, norms;
                    Vector2[] uvs;
                    try
                    {
                        verts = mesh.vertices;
                        norms = mesh.normals;
                        uvs = mesh.uv;
                    }
                    catch { continue; }
                    if (verts == null || verts.Length == 0) continue;
                    bool hasN = norms != null && norms.Length == verts.Length;
                    bool hasUV = uvs != null && uvs.Length == verts.Length;

                    // 플레이 중 '정적 합치기(static batching)'된 물체는 큰 합친 메쉬의 일부만 자기 것
                    //  → 그 부분만, 이미 월드 좌표인 점을 그대로 씀
                    int subStart = 0, subCount = mesh.subMeshCount;
                    Matrix4x4 m = mr.transform.localToWorldMatrix;
                    if (mr.isPartOfStaticBatch)
                    {
                        subStart = mr.subMeshStartIndex;
                        subCount = Mathf.Max(1, mats.Length);
                        m = Matrix4x4.identity;   // 합쳐진 메쉬의 점은 이미 월드 좌표
                    }
                    if (subStart >= mesh.subMeshCount) continue;
                    subCount = Mathf.Min(subCount, mesh.subMeshCount - subStart);

                    string oname = Clean(mr.gameObject.name) + "#" + count;
                    objectNames.Add(oname + "\t" + Path_(mr.transform));
                    obj.Append("o ").AppendLine(oname);

                    for (int s = 0; s < subCount; s++)
                    {
                        var mat = mats.Length == 0 ? null : mats[Mathf.Min(s, mats.Length - 1)];
                        string mname = MaterialName(mat, dir, mtl, matNames, texFiles);
                        Vector2 scale = Vector2.one, offset = Vector2.zero;
                        if (mat != null)
                        {
                            string texProp = mat.HasProperty("_BaseMap") ? "_BaseMap" : (mat.HasProperty("_MainTex") ? "_MainTex" : null);
                            if (texProp != null)
                            {
                                scale = mat.GetTextureScale(texProp);
                                offset = mat.GetTextureOffset(texProp);
                            }
                        }

                        // 이 서브메쉬가 쓰는 점만 골라서 새 번호를 매김
                        var tris = mesh.GetTriangles(subStart + s);
                        if (tris.Length < 3) continue;
                        var remap = new Dictionary<int, int>();
                        var order = new List<int>();
                        foreach (int idx in tris)
                            if (!remap.ContainsKey(idx)) { remap[idx] = order.Count; order.Add(idx); }

                        foreach (int idx in order)
                        {
                            var pw = m.MultiplyPoint3x4(verts[idx]);
                            obj.Append("v ").Append(F(-pw.x)).Append(' ').Append(F(pw.y)).Append(' ').Append(F(pw.z)).Append('\n');
                        }
                        if (hasUV)
                            foreach (int idx in order)
                                obj.Append("vt ").Append(F(uvs[idx].x * scale.x + offset.x)).Append(' ').Append(F(uvs[idx].y * scale.y + offset.y)).Append('\n');
                        if (hasN)
                            foreach (int idx in order)
                            {
                                var nw = m.MultiplyVector(norms[idx]).normalized;
                                obj.Append("vn ").Append(F(-nw.x)).Append(' ').Append(F(nw.y)).Append(' ').Append(F(nw.z)).Append('\n');
                            }

                        obj.Append("usemtl ").AppendLine(mname);
                        for (int t = 0; t + 2 < tris.Length; t += 3)
                        {
                            // 좌우가 뒤집히므로 삼각형 순서를 바꿔서 면 방향 유지
                            obj.Append('f');
                            Corner(obj, remap[tris[t]], vNext, hasUV ? vtNext : -1, hasN ? nNext : -1);
                            Corner(obj, remap[tris[t + 2]], vNext, hasUV ? vtNext : -1, hasN ? nNext : -1);
                            Corner(obj, remap[tris[t + 1]], vNext, hasUV ? vtNext : -1, hasN ? nNext : -1);
                            obj.Append('\n');
                        }
                        vNext += order.Count;
                        if (hasUV) vtNext += order.Count;
                        if (hasN) nNext += order.Count;
                    }
                    count++;
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            File.WriteAllText(Path.Combine(dir, "scene.obj"), obj.ToString(), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(dir, "scene.mtl"), mtl.ToString(), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(dir, "scene.json"), BuildJson(objectNames), new UTF8Encoding(false));

            string msg = $"내보내기 완료!\n\n물체 {count}개, 텍스처 {texFiles.Count}개\n저장 위치: {dir}\n\n이제 블렌더 스크립트를 실행하세요.";
            if (!Application.isPlaying)
                msg += "\n\n(참고: 플레이 중이 아니라서 창구 유리·가벽처럼 게임이 시작될 때 만들어지는 것은 빠졌어요. 플레이 중에 다시 누르면 들어가요.)";
            Debug.Log("[컷신 내보내기] " + msg.Replace("\n", " "));
            EditorUtility.DisplayDialog("DEAD LETTER 컷신", msg, "확인");
        }

        static void Corner(StringBuilder sb, int local, int vStart, int vtStart, int nStart)
        {
            sb.Append(' ').Append(vStart + local);
            if (vtStart < 0 && nStart < 0) return;
            sb.Append('/');
            if (vtStart >= 0) sb.Append(vtStart + local);
            if (nStart >= 0) sb.Append('/').Append(nStart + local);
        }

        static bool IsUnder(Transform t, List<Transform> roots)
        {
            foreach (var r in roots)
                if (r != null && (t == r || t.IsChildOf(r))) return true;
            return false;
        }

        static string Path_(Transform t)
        {
            var sb = new StringBuilder(t.name);
            for (var p = t.parent; p != null; p = p.parent) sb.Insert(0, p.name + "/");
            return sb.ToString();
        }

        static string Clean(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s) sb.Append(char.IsWhiteSpace(c) || c == '#' ? '_' : c);
            return sb.Length > 0 ? sb.ToString() : "obj";
        }

        static string F(float v) => v.ToString("0.#####", Inv);

        static string MaterialName(Material mat, string dir, StringBuilder mtl, Dictionary<string, string> names, Dictionary<int, string> texFiles)
        {
            string key = mat == null ? "__none" : mat.GetInstanceID().ToString(Inv);
            if (names.TryGetValue(key, out var existing)) return existing;
            string name = "m" + names.Count;
            names[key] = name;

            Color col = Color.white;
            Texture tex = null;
            float alpha = 1f;
            Color emit = Color.black;
            if (mat != null)
            {
                if (mat.HasProperty("_BaseColor")) col = mat.GetColor("_BaseColor");
                else if (mat.HasProperty("_Color")) col = mat.GetColor("_Color");
                if (mat.HasProperty("_BaseMap")) tex = mat.GetTexture("_BaseMap");
                if (tex == null && mat.HasProperty("_MainTex")) tex = mat.GetTexture("_MainTex");
                bool transparent = (mat.HasProperty("_Surface") && mat.GetFloat("_Surface") > 0.5f) || mat.renderQueue >= 3000;
                if (transparent) alpha = col.a;
                if (mat.IsKeywordEnabled("_EMISSION") && mat.HasProperty("_EmissionColor")) emit = mat.GetColor("_EmissionColor");
            }
            Color lin = col.linear;
            mtl.Append("newmtl ").AppendLine(name);
            mtl.Append("Kd ").Append(F(lin.r)).Append(' ').Append(F(lin.g)).Append(' ').Append(F(lin.b)).Append('\n');
            mtl.AppendLine("Ks 0.05 0.05 0.05");
            mtl.AppendLine("Ns 20");
            if (alpha < 0.999f) mtl.Append("d ").Append(F(alpha)).Append('\n');
            if (emit.maxColorComponent > 0.01f)
            {
                Color e = emit.linear;
                mtl.Append("Ke ").Append(F(e.r)).Append(' ').Append(F(e.g)).Append(' ').Append(F(e.b)).Append('\n');
            }
            if (tex != null)
            {
                string file = SaveTexture(tex, dir, texFiles);
                if (file != null)
                {
                    mtl.Append("map_Kd ").AppendLine(file);
                    if (alpha < 0.999f || (mat != null && mat.HasProperty("_AlphaClip") && mat.GetFloat("_AlphaClip") > 0.5f))
                        mtl.Append("map_d ").AppendLine(file);
                }
            }
            mtl.Append('\n');
            return name;
        }

        static string SaveTexture(Texture tex, string dir, Dictionary<int, string> texFiles)
        {
            int id = tex.GetInstanceID();
            if (texFiles.TryGetValue(id, out var f)) return f;
            string file = "tex_" + texFiles.Count + ".png";
            try
            {
                int w = tex.width, h = tex.height;
                float k = Mathf.Min(1f, MaxTextureSize / (float)Mathf.Max(w, h));
                w = Mathf.Max(1, Mathf.RoundToInt(w * k));
                h = Mathf.Max(1, Mathf.RoundToInt(h * k));
                var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                var prev = RenderTexture.active;
                Graphics.Blit(tex, rt);
                RenderTexture.active = rt;
                var copy = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
                copy.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                copy.Apply();
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                File.WriteAllBytes(Path.Combine(dir, file), copy.EncodeToPNG());
                Object.DestroyImmediate(copy);
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[컷신 내보내기] 텍스처 저장 실패: " + tex.name + " / " + e.Message);
                file = null;
            }
            texFiles[id] = file;
            return file;
        }

        // 블렌더 좌표 (오른손, Z 위): (-x, -z, y)
        static string B(Vector3 u) => "[" + F(-u.x) + "," + F(-u.z) + "," + F(u.y) + "]";

        static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\t", "\\t");

        static string BuildJson(List<string> objectNames)
        {
            var sb = new StringBuilder();
            sb.Append("{\n\"version\": 1,\n\"lights\": [\n");
            bool first = true;
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (!l.enabled || !l.gameObject.activeInHierarchy || l.intensity <= 0f) continue;
                if (!first) sb.Append(",\n");
                first = false;
                Color c = l.color;
                sb.Append("{\"name\":\"").Append(Esc(l.name)).Append("\",\"type\":\"").Append(l.type.ToString())
                  .Append("\",\"pos\":").Append(B(l.transform.position))
                  .Append(",\"dir\":").Append(B(l.transform.forward))
                  .Append(",\"color\":[").Append(F(c.r)).Append(',').Append(F(c.g)).Append(',').Append(F(c.b)).Append(']')
                  .Append(",\"intensity\":").Append(F(l.intensity))
                  .Append(",\"range\":").Append(F(l.range))
                  .Append(",\"spot\":").Append(F(l.spotAngle)).Append('}');
            }
            sb.Append("\n],\n");
            var cam = Camera.main;
            if (cam != null)
                sb.Append("\"camera\": {\"pos\":").Append(B(cam.transform.position)).Append(",\"dir\":").Append(B(cam.transform.forward))
                  .Append(",\"fov\":").Append(F(cam.fieldOfView)).Append("},\n");
            sb.Append("\"playing\": ").Append(Application.isPlaying ? "true" : "false").Append(",\n");
            sb.Append("\"objects\": [\n");
            for (int i = 0; i < objectNames.Count; i++)
            {
                var parts = objectNames[i].Split('\t');
                sb.Append("{\"obj\":\"").Append(Esc(parts[0])).Append("\",\"path\":\"").Append(Esc(parts[1])).Append("\"}");
                sb.Append(i + 1 < objectNames.Count ? ",\n" : "\n");
            }
            sb.Append("]\n}\n");
            return sb.ToString();
        }
    }
}
