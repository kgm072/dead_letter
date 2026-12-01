using System.Text;
using UnityEngine;

namespace DeadLetter.Interaction
{
    /// <summary>
    /// 이름으로 맵 물체를 찾을 때: 오브젝트 이름과 메시 이름을 둘 다 보고,
    /// 한글 조합 방식(맥/윈도우) 차이와 띄어쓰기·'-'·'_' 차이를 무시한다.
    /// </summary>
    public static class SceneNameUtil
    {
        public static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            string n;
            try { n = s.Normalize(NormalizationForm.FormC); } catch { n = s; }
            var sb = new StringBuilder(n.Length);
            foreach (char c in n)
                if (c != ' ' && c != '-' && c != '_' && c != '.' && c != '(' && c != ')') sb.Append(char.ToLowerInvariant(c));
            return sb.ToString();
        }

        /// <summary>오브젝트 이름이나 메시 이름에 key 가 들어 있는지</summary>
        public static bool Has(Component c, string key)
        {
            if (c == null) return false;
            string k = Clean(key);
            if (Clean(c.gameObject.name).Contains(k)) return true;
            if (c.TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null && Clean(mf.sharedMesh.name).Contains(k)) return true;
            return false;
        }

        public static bool HasAny(Component c, params string[] keys)
        {
            foreach (string k in keys) if (Has(c, k)) return true;
            return false;
        }

        /// <summary>창구 책상 (이름 → 없으면 신원 조회 모니터·손님 자리 근처의 가장 큰 보이는 모델)</summary>
        public static MeshRenderer FindCounterDesk(bool includeInactive = false)
        {
            MeshRenderer[] all = Object.FindObjectsByType<MeshRenderer>(includeInactive ? FindObjectsInactive.Include : FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            foreach (MeshRenderer r in all)
                if (r != null && (includeInactive || r.enabled) && HasAny(r, "창구-책상", "창구책상") && !IsGraybox(r.transform))
                    return r;

            // 이름으로 못 찾으면 위치로: 신원 조회 모니터(Counter CRT Monitor) 또는 손님 자리 근처
            Vector3? anchor = null;
            foreach (MonoBehaviour mb in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (mb != null && mb.GetType().Name == "DayOneIdentityMonitor") { anchor = mb.transform.position; break; }
            if (anchor == null)
                foreach (Transform t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (t.name == "Counter Waiting Point" || t.name == "Counter Service Desk") { anchor = t.position; break; }
            if (anchor == null) return null;

            MeshRenderer best = null; float bestScore = 0f;
            foreach (MeshRenderer r in all)
            {
                if (r == null || (!includeInactive && !r.enabled) || IsGraybox(r.transform)) continue;
                Bounds b = r.bounds;
                if (b.size.x > 6f || b.size.z > 6f || b.size.y > 3f) continue;           // 방 전체 모델 제외
                if (Mathf.Max(b.size.x, b.size.z) < 1.2f) continue;                        // 책상만큼 커야 함
                float d = Vector2.Distance(new Vector2(b.center.x, b.center.z), new Vector2(anchor.Value.x, anchor.Value.z));
                if (d > 2.5f) continue;
                float score = b.size.x * b.size.z / (1f + d);
                if (score > bestScore) { bestScore = score; best = r; }
            }
            return best;
        }

        /// <summary>작업실 컨베이어 벨트 모델들 (이름 → 없으면 컨베이어 단말 근처의 큰 모델)</summary>
        public static System.Collections.Generic.List<MeshRenderer> FindConveyors()
        {
            var list = new System.Collections.Generic.List<MeshRenderer>();
            MeshRenderer[] all = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None);
            foreach (MeshRenderer r in all)
                if (r != null && r.enabled && HasAny(r, "콘베이어", "컨베이어") && !IsGraybox(r.transform)) list.Add(r);
            if (list.Count > 0) return list;
            Vector3? anchor = null;
            foreach (MonoBehaviour mb in Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
                if (mb != null && mb.GetType().Name == "Day2ConveyorTerminal") { anchor = mb.transform.position; break; }
            if (anchor == null) return list;
            MeshRenderer best = null; float bestScore = 0f;
            foreach (MeshRenderer r in all)
            {
                if (r == null || !r.enabled || IsGraybox(r.transform)) continue;
                Bounds b = r.bounds;
                if (b.size.x > 7f || b.size.z > 7f || b.size.y > 1.6f || Mathf.Max(b.size.x, b.size.z) < 1.5f) continue;
                float d = Vector2.Distance(new Vector2(b.ClosestPoint(anchor.Value).x, b.ClosestPoint(anchor.Value).z), new Vector2(anchor.Value.x, anchor.Value.z));
                if (d > 1.5f) continue;
                float score = b.size.x * b.size.z / (1f + d);
                if (score > bestScore) { bestScore = score; best = r; }
            }
            if (best != null) list.Add(best);
            return list;
        }

        /// <summary>
        /// 컨베이어 벨트 위(또는 그 위 공중)에 있는 상자 크기의 물체들.
        /// 컨베이어 자체·컨베이어 단말·창고 빈 박스·포장 박스·업무 물품·우편함만 빼고 전부.
        /// </summary>
        public static System.Collections.Generic.List<Renderer> FindBoxesOverConveyor(out Bounds conveyorBounds, out string conveyorName)
        {
            var result = new System.Collections.Generic.List<Renderer>();
            conveyorBounds = default; conveyorName = "";
            var conveyors = FindConveyors();
            if (conveyors.Count == 0) return result;
            Bounds cb = conveyors[0].bounds;
            foreach (MeshRenderer r in conveyors) cb.Encapsulate(r.bounds);
            conveyorBounds = cb; conveyorName = conveyors[0].name;
            foreach (Renderer r in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                if (r is ParticleSystemRenderer || r is LineRenderer || r is TrailRenderer) continue;
                bool own = false;
                foreach (MeshRenderer c in conveyors)
                    if (r == c || r.transform.IsChildOf(c.transform) || c.transform.IsChildOf(r.transform)) own = true;
                if (own) continue;
                Bounds b = r.bounds;
                float big = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
                if (big > 1.5f || big < 0.1f) continue;
                if (b.center.x < cb.min.x - 0.15f || b.center.x > cb.max.x + 0.15f || b.center.z < cb.min.z - 0.15f || b.center.z > cb.max.z + 0.15f) continue;
                if (b.min.y < cb.min.y + 0.12f || b.max.y > cb.max.y + 1.3f) continue;
                if (IsProtected(r.transform)) continue;
                result.Add(r);
            }
            return result;
        }

        /// <summary>지우면 안 되는 것: 업무용 박스·물품·단말·우편함·조명·손님·유리</summary>
        public static bool IsProtected(Transform t)
        {
            for (Transform p = t; p != null; p = p.parent)
            {
                if (p.GetComponent<Light>() != null) return true;
                string n = p.name;
                if (n.Contains("Glass")) return true;
                foreach (MonoBehaviour mb in p.GetComponents<MonoBehaviour>())
                {
                    if (mb == null) continue;
                    switch (mb.GetType().Name)
                    {
                        case "Day2EmptyBox": case "Day2PackedBox": case "Day2WorldItem": case "Day2ConveyorTerminal":
                        case "Day2PackingStation": case "Day2BoxStampTool": case "MailDropBox": case "TestCustomerNPC":
                        case "HingedDoor": case "DayOneIdentityMonitor": case "LetterWorkstation": case "FirstPersonController":
                            return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// 그레이박스 시절 기본 도형(큐브·원기둥 등)으로 만든 모형인지.
        /// (아트 모델도 'DEAD LETTER - Graybox' 아래에 들어 있으므로 부모 이름으로 판단하면 안 됨)
        /// </summary>
        public static bool IsGraybox(Transform t)
        {
            if (t == null || !t.TryGetComponent(out MeshFilter mf) || mf.sharedMesh == null) return false;
            switch (mf.sharedMesh.name)
            {
                case "Cube": case "Cylinder": case "Sphere": case "Capsule": case "Plane": case "Quad":
                    return true;
                default:
                    return false;
            }
        }
    }
}
