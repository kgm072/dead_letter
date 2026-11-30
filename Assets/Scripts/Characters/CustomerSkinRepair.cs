using System.Collections.Generic;
using UnityEngine;

namespace DeadLetter.Characters
{
    /// <summary>
    /// 자동 리깅 모델의 잘못된 스킨 가중치를 고친다.
    /// 모범생 모델은 다리 정점의 12~14%가 반대쪽 다리 뼈에 묶여 있어서 (최대 93%),
    /// 다리를 움직이면 바지가 꼬이고 찢어졌다. 몸 중심선 기준으로 왼쪽 정점이 오른쪽 뼈에 묶여 있으면
    /// 같은 이름의 왼쪽 뼈로 옮긴다 (반대도 마찬가지). 정상 모델은 바뀌는 정점이 거의 없다.
    /// 또 몸통 정점이 아래팔/손 뼈에 묶여 있으면(팔을 내릴 때 재킷이 찢어짐) 가까운 상위 뼈로 옮긴다.
    /// 원본 메시는 건드리지 않고 복사본을 만들어 쓴다.
    /// </summary>
    public static class CustomerSkinRepair
    {
        private static readonly Dictionary<Mesh, Mesh> Cache = new();
        private static readonly Dictionary<Mesh, Mesh> WeldCache = new();

        /// <summary>
        /// 같은 자리에 겹쳐 있는 정점(옷 앞섶 가운데처럼 좌우 반쪽이 따로 만든 이음새)의 가중치를 똑같이 맞춰
        /// 팔·어깨를 움직여도 이음새가 벌어지지 않게 한다. 모든 손님 모델에 쓴다.
        /// </summary>
        public static int WeldSeams(SkinnedMeshRenderer smr)
        {
            Mesh source = smr.sharedMesh;
            if (source == null || !source.isReadable) return 0;
            if (WeldCache.TryGetValue(source, out Mesh cached)) { smr.sharedMesh = cached; return -1; }
            if (WeldCache.ContainsValue(source)) return -1;
            Vector3[] verts = source.vertices;
            BoneWeight[] weights = source.boneWeights;
            if (weights.Length != verts.Length || verts.Length == 0) return 0;
            Vector3 size = source.bounds.size;
            float height = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
            float q = 1f / Mathf.Max(1e-6f, height * 0.0006f);

            var groups = new Dictionary<Vector3Int, List<int>>();
            for (int i = 0; i < verts.Length; i++)
            {
                var k = new Vector3Int(Mathf.RoundToInt(verts[i].x * q), Mathf.RoundToInt(verts[i].y * q), Mathf.RoundToInt(verts[i].z * q));
                if (!groups.TryGetValue(k, out var list)) groups[k] = list = new List<int>(2);
                list.Add(i);
            }
            int changed = 0;
            var acc = new Dictionary<int, float>(8);
            foreach (List<int> g in groups.Values)
            {
                if (g.Count < 2) continue;
                bool same = true;
                for (int j = 1; j < g.Count && same; j++) same = SameWeight(weights[g[0]], weights[g[j]]);
                if (same) continue;
                acc.Clear();
                foreach (int i in g)
                {
                    BoneWeight w = weights[i];
                    AddW(acc, w.boneIndex0, w.weight0); AddW(acc, w.boneIndex1, w.weight1);
                    AddW(acc, w.boneIndex2, w.weight2); AddW(acc, w.boneIndex3, w.weight3);
                }
                BoneWeight avg = ToBoneWeight(acc);
                foreach (int i in g) weights[i] = avg;
                changed += g.Count;
            }
            if (changed == 0) { WeldCache[source] = source; return 0; }
            Mesh welded = Object.Instantiate(source);
            welded.name = source.name + " (Seams Welded)";
            welded.boneWeights = weights;
            WeldCache[source] = welded;
            smr.sharedMesh = welded;
            return changed;
        }

        private static void AddW(Dictionary<int, float> a, int index, float weight)
        {
            if (weight <= 0f || index < 0) return;
            a.TryGetValue(index, out float e);
            a[index] = e + weight;
        }

        private static bool SameWeight(BoneWeight a, BoneWeight b) =>
            a.boneIndex0 == b.boneIndex0 && a.boneIndex1 == b.boneIndex1 && a.boneIndex2 == b.boneIndex2 && a.boneIndex3 == b.boneIndex3 &&
            Mathf.Abs(a.weight0 - b.weight0) < 1e-3f && Mathf.Abs(a.weight1 - b.weight1) < 1e-3f &&
            Mathf.Abs(a.weight2 - b.weight2) < 1e-3f && Mathf.Abs(a.weight3 - b.weight3) < 1e-3f;

        private static readonly string[] ArmChainKeys =
            { "LowerArm", "ForeArm", "Forearm", "Hand", "Thumb", "Index", "Middle", "Ring", "Pinky", "Finger" };

        private static readonly string[] LegKeys = { "UpperLeg", "LowerLeg", "Foot", "Toes", "Thigh", "Calf", "Toe0", "UpLeg", "Leg", "ToeBase", "Toe_End" };

        public static int Repair(SkinnedMeshRenderer smr)
        {
            Mesh source = smr.sharedMesh;
            if (source == null || !source.isReadable) return 0;
            if (Cache.TryGetValue(source, out Mesh cached))
            {
                smr.sharedMesh = cached;
                return -1;
            }

            Transform[] bones = smr.bones;
            Matrix4x4[] bindposes = source.bindposes;
            if (bones == null || bones.Length == 0 || bindposes.Length < bones.Length) return 0;

            // 뼈 이름 → 인덱스, 메시 공간에서의 관절 위치
            var indexOf = new Dictionary<string, int>();
            var joint = new Vector3[bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i] == null) continue;
                indexOf[bones[i].name] = i;
                joint[i] = bindposes[i].inverse.GetColumn(3);
            }

            int left = Find(indexOf, "Left_UpperLeg", "Bip001 L Thigh", "mixamorig:LeftUpLeg");
            int right = Find(indexOf, "Right_UpperLeg", "Bip001 R Thigh", "mixamorig:RightUpLeg");
            if (left < 0 || right < 0) return 0;

            Vector3 axis = (joint[right] - joint[left]).normalized;
            Vector3 center = (joint[right] + joint[left]) * 0.5f;
            Vector3 size = source.bounds.size;
            float height = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
            float margin = height * 0.005f;   // 중심선 근처(가랑이)는 그대로 둔다
            float armMin = height * 0.08f;    // 팔 뼈는 몸통 바깥 정점만 고친다

            // 뼈마다 쪽(-1 왼쪽, +1 오른쪽)과 거울 뼈 인덱스
            int[] side = new int[bones.Length];
            int[] mirror = new int[bones.Length];
            bool[] isLeg = new bool[bones.Length];
            bool[] isArmChain = new bool[bones.Length];
            int[] parent = new int[bones.Length];
            var children = new List<int>[bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                mirror[i] = -1;
                if (bones[i] == null) continue;
                string n = bones[i].name;
                side[i] = SideOf(n);
                string m = MirrorName(n);
                if (m != null && indexOf.TryGetValue(m, out int mi)) mirror[i] = mi;
                foreach (string k in LegKeys)
                    if (n.Contains(k)) { isLeg[i] = true; break; }
                foreach (string k in ArmChainKeys)
                    if (n.Contains(k)) { isArmChain[i] = true; break; }
            }
            for (int i = 0; i < bones.Length; i++)
            {
                parent[i] = -1;
                Transform p = bones[i] != null ? bones[i].parent : null;
                while (p != null)
                {
                    if (indexOf.TryGetValue(p.name, out int pi)) { parent[i] = pi; break; }
                    p = p.parent;
                }
                if (parent[i] >= 0)
                    (children[parent[i]] ??= new List<int>()).Add(i);
            }
            float farLimit = height * 0.15f; // 팔 뼈에서 이보다 먼 정점은 그 뼈를 따라가면 안 된다

            Vector3[] verts = source.vertices;
            BoneWeight[] weights = source.boneWeights;
            if (weights.Length != verts.Length) return 0;

            int changed = 0;
            var acc = new Dictionary<int, float>(8);
            int Map(int index, Vector3 p, int vs, float s, ref bool modified)
            {
                int target = index;
                // 1) 반대쪽 뼈 → 같은 쪽 뼈
                if (vs != 0 && side[target] == -vs && mirror[target] >= 0 && (isLeg[target] || Mathf.Abs(s) > armMin))
                {
                    target = mirror[target];
                    modified = true;
                }
                // 2) 멀리 떨어진 아래팔/손 뼈 → 가까운 상위 뼈
                if (isArmChain[target])
                {
                    int guard = 0;
                    while (target >= 0 && isArmChain[target] && parent[target] >= 0 &&
                           SegmentDistance(p, target, joint, children) > farLimit && guard++ < 8)
                    {
                        target = parent[target];
                        modified = true;
                    }
                }
                return target;
            }

            for (int v = 0; v < verts.Length; v++)
            {
                float s = Vector3.Dot(verts[v] - center, axis);
                int vs = s > margin ? 1 : (s < -margin ? -1 : 0);

                BoneWeight w = weights[v];
                acc.Clear();
                bool modified = false;
                Add(acc, w.boneIndex0, w.weight0, verts[v], vs, s, ref modified);
                Add(acc, w.boneIndex1, w.weight1, verts[v], vs, s, ref modified);
                Add(acc, w.boneIndex2, w.weight2, verts[v], vs, s, ref modified);
                Add(acc, w.boneIndex3, w.weight3, verts[v], vs, s, ref modified);
                if (!modified) continue;

                weights[v] = ToBoneWeight(acc);
                changed++;
            }

            void Add(Dictionary<int, float> a, int index, float weight, Vector3 p, int vs, float s, ref bool modified)
            {
                if (weight <= 0f || index < 0 || index >= bones.Length) return;
                int target = Map(index, p, vs, s, ref modified);
                a.TryGetValue(target, out float existing);
                a[target] = existing + weight;
            }

            Mesh repaired = Object.Instantiate(source);
            repaired.name = source.name + " (Skin Repaired)";
            repaired.boneWeights = weights;
            Cache[source] = repaired;
            smr.sharedMesh = repaired;
            return changed;
        }

        private static float SegmentDistance(Vector3 p, int bone, Vector3[] joint, List<int>[] children)
        {
            Vector3 a = joint[bone];
            List<int> kids = children[bone];
            if (kids == null || kids.Count == 0)
                return Vector3.Distance(p, a);
            float best = float.MaxValue;
            foreach (int k in kids)
            {
                Vector3 b = joint[k];
                Vector3 ab = b - a;
                float t = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
                best = Mathf.Min(best, Vector3.Distance(p, a + ab * t));
            }
            return best;
        }

        private static BoneWeight ToBoneWeight(Dictionary<int, float> acc)
        {
            var list = new List<KeyValuePair<int, float>>(acc);
            list.Sort((a, b) => b.Value.CompareTo(a.Value));
            float total = 0f;
            for (int i = 0; i < list.Count && i < 4; i++) total += list[i].Value;
            if (total <= 0f) total = 1f;
            BoneWeight bw = new BoneWeight();
            if (list.Count > 0) { bw.boneIndex0 = list[0].Key; bw.weight0 = list[0].Value / total; }
            if (list.Count > 1) { bw.boneIndex1 = list[1].Key; bw.weight1 = list[1].Value / total; }
            if (list.Count > 2) { bw.boneIndex2 = list[2].Key; bw.weight2 = list[2].Value / total; }
            if (list.Count > 3) { bw.boneIndex3 = list[3].Key; bw.weight3 = list[3].Value / total; }
            return bw;
        }

        private static int Find(Dictionary<string, int> map, params string[] names)
        {
            foreach (string n in names)
                if (map.TryGetValue(n, out int i)) return i;
            return -1;
        }

        private static int SideOf(string n)
        {
            if (n.StartsWith("Left_") || n.StartsWith("Bip001 L ") || n.StartsWith("mixamorig:Left")) return -1;
            if (n.StartsWith("Right_") || n.StartsWith("Bip001 R ") || n.StartsWith("mixamorig:Right")) return 1;
            return 0;
        }

        private static string MirrorName(string n)
        {
            (string a, string b)[] pairs = { ("Left_", "Right_"), ("Bip001 L ", "Bip001 R "), ("mixamorig:Left", "mixamorig:Right") };
            foreach (var (a, b) in pairs)
            {
                if (n.StartsWith(a)) return b + n.Substring(a.Length);
                if (n.StartsWith(b)) return a + n.Substring(b.Length);
            }
            return null;
        }
    }
}
