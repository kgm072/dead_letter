using System.Collections;
using System.Collections.Generic;
using DeadLetter.Atmosphere;
using DeadLetter.Characters;
using UnityEngine;

namespace DeadLetter.UI
{
    /// <summary>
    /// (v132) 신원 확인 창 옆 증명사진.
    /// 손님의 '1일차' 모델을 화면 밖(아주 아래쪽)에 잠깐 세워 놓고, 그 사람만 보는 카메라로 얼굴·어깨를 찍어 둔다.
    /// 2·3일차에도 같은 1일차 사진을 쓴다 (등록된 사진이니까). 한 번 찍은 사진은 게임이 끝날 때까지 다시 씀.
    /// </summary>
    public static class IdentityPortrait
    {
        private const int Layer = 31;                       // 사진 찍을 때만 쓰는 층 (다른 것은 안 찍힘)
        private static readonly Vector3 Studio = new(0f, -500f, 0f);
        private static readonly Dictionary<string, RenderTexture> cache = new();
        private static readonly HashSet<string> busy = new();
        private static readonly HashSet<string> liveShot = new();   // (v141) 실제 모습으로 찍은 사진
        private static PortraitRunner runner;

        private sealed class PortraitRunner : MonoBehaviour { }

        public static Texture Get(string customerId) =>
            !string.IsNullOrEmpty(customerId) && cache.TryGetValue(customerId, out RenderTexture rt) && rt != null ? rt : null;

        /// <summary>아직 사진이 없으면 찍기 시작 (다음 프레임에 생김)</summary>
        public static void Request(MonoBehaviour host, string customerId)
        {
            if (host == null || string.IsNullOrEmpty(customerId) || busy.Contains(customerId)) return;
            if (Get(customerId) != null && liveShot.Contains(customerId)) return;
            CustomerVisualSet set = Object.FindAnyObjectByType<CustomerVisualSet>(FindObjectsInactive.Include);
            if (set == null) return;
            CustomerVisualSet.Entry entry = null, anyDay = null;
            foreach (CustomerVisualSet.Entry e in set.Entries)
            {
                if (e == null || e.model == null || e.customerId != customerId) continue;
                if (e.day == 1) { entry = e; break; }
                if (e.day == 0 && anyDay == null) anyDay = e;
            }
            entry ??= anyDay;
            if (entry == null) return;
            // (v141) 1일차에 그 손님이 지금 창구에 서 있으면, 게임 속 실제 모습(리깅 보정·자세 그대로)을 복사해서 찍음
            GameObject live = null;
            CustomerProceduralAnimator anim = set.CurrentAnimator;
            if (anim != null && anim.gameObject.name == $"Customer Model (DAY 1 {customerId})") live = anim.gameObject;
            if (Get(customerId) != null && live == null) return;   // 이미 사진 있음 (실제 모습으로 다시 찍을 수 없을 때)
            busy.Add(customerId);
            // 창이 닫혀도 끝까지 찍게 따로 둔 도우미에서 실행
            if (runner == null)
            {
                var go = new GameObject("ID Photo Runner") { hideFlags = HideFlags.HideInHierarchy };
                Object.DontDestroyOnLoad(go);
                runner = go.AddComponent<PortraitRunner>();
            }
            runner.StartCoroutine(Shoot(customerId, entry, live));
        }

        private static IEnumerator Shoot(string id, CustomerVisualSet.Entry entry, GameObject live)
        {
            bool isLive = live != null;
            GameObject model;
            Vector3 liveFwd = Vector3.forward;
            if (isLive)
            {
                // 꺼진 상자 아래에 복사 → 복사본의 스크립트가 깨어나기 전에 지움
                Camera pc = Camera.main;
                liveFwd = pc != null ? pc.transform.position - live.transform.position : live.transform.forward;
                liveFwd.y = 0f;
                var holder = new GameObject("ID Photo Holder");
                holder.SetActive(false);
                model = Object.Instantiate(live, live.transform.position, live.transform.rotation, holder.transform);
                foreach (MonoBehaviour mb in model.GetComponentsInChildren<MonoBehaviour>(true)) Object.DestroyImmediate(mb);
                model.transform.SetParent(null, true);
                Object.Destroy(holder);
                model.SetActive(true);
                model.transform.position = Studio;
                Report.AppendLine($"[IdentityPortrait] '{id}': 창구에 선 실제 모습으로 찍음");
            }
            else
            {
                model = Object.Instantiate(entry.model);
                model.transform.SetPositionAndRotation(Studio, Quaternion.identity);
            }
            model.name = "ID Photo Model (" + id + ")";
            foreach (Collider c in model.GetComponentsInChildren<Collider>(true)) c.enabled = false;
            foreach (Animator a in model.GetComponentsInChildren<Animator>(true)) a.enabled = false;

            // 조명 없이도 텍스처 색이 그대로 보이게 (스스로 밝음)
            Texture tex = isLive ? null : entry.baseMap;
            if (tex == null && !isLive && entry.material != null)
                tex = entry.material.HasProperty("_BaseMap") ? entry.material.GetTexture("_BaseMap") : entry.material.mainTexture;
            Shader sh = Shader.Find("DeadLetter/FlatDark");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
            var mats = new List<Material>();
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
            {
                r.gameObject.layer = Layer;
                if (r is SkinnedMeshRenderer smr)
                {
                    smr.updateWhenOffscreen = true;
                    // (v140) 게임 속 손님과 똑같이 리깅(스킨) 오류를 고친 뒤 찍음 (인형탈·모범생 모델이 깨져 찍히던 것)
                    if (!isLive) try
                    {
                        if (entry.repairSkinWeights) CustomerSkinRepair.Repair(smr);
                        CustomerSkinRepair.WeldSeams(smr);
                    }
                    catch (System.Exception e) { Report.AppendLine($"[IdentityPortrait] '{id}' 스킨 고치기 실패: {e.Message}"); }
                    smr.quality = SkinQuality.Bone4;
                }
                var arr = new Material[Mathf.Max(1, r.sharedMaterials.Length)];
                for (int i = 0; i < arr.Length; i++)
                {
                    Material src = r.sharedMaterials.Length > i ? r.sharedMaterials[i] : null;
                    if (isLive && src != null)
                    {
                        // (v143) 실제 모습: 게임 속 재질을 그대로 복사해서 씀 (양면·투명·눈코입 텍스처 설정 유지)
                        //  조명이 없어도 보이게 스스로 밝게만 만듦
                        var lm = new Material(src);
                        if (lm.HasProperty("_SelfBrightness")) lm.SetFloat("_SelfBrightness", 1f);
                        else
                        {
                            Texture bt = lm.HasProperty("_BaseMap") ? lm.GetTexture("_BaseMap") : lm.mainTexture;
                            if (lm.HasProperty("_EmissionMap")) lm.SetTexture("_EmissionMap", bt);
                            if (lm.HasProperty("_EmissionColor")) lm.SetColor("_EmissionColor", new Color(0.85f, 0.85f, 0.85f, 1f));
                            lm.EnableKeyword("_EMISSION");
                            lm.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                        }
                        arr[i] = lm;
                        mats.Add(lm);
                        continue;
                    }
                    Texture t = tex;
                    if (t == null && src != null) t = src.HasProperty("_BaseMap") ? src.GetTexture("_BaseMap") : src.mainTexture;
                    var m = new Material(sh);
                    if (t != null && m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", t);
                    if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.white);
                    if (m.HasProperty("_SelfBrightness")) m.SetFloat("_SelfBrightness", 1f);
                    if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);   // (v143) 양면으로 (뒤집힌 면이 빠져 모델이 깨져 보이던 것)
                    arr[i] = m;
                    mats.Add(m);
                }
                r.sharedMaterials = arr;
            }
            foreach (Transform t in model.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = Layer;

            // 키 맞추기
            Bounds b = Measure(model);
            if (!isLive && b.size.y > 0.0001f) model.transform.localScale = Vector3.one * (entry.height / b.size.y);
            // (v138) 정면은 게임 속과 같은 방식(다리 좌우)으로 짐작하고,
            //  양발 발끝 방향이 또렷하게 그 반대를 가리킬 때만 뒤집음 (인형탈 뒷모습 문제. 모범생 등은 예전 그대로)
            Vector3 fwd = CustomerProceduralAnimator.EstimateForward(model.transform);
            fwd.y = 0f;
            Vector3 toe = ToeForward(model.transform, out bool byToe);
            bool flipped = byToe && fwd.sqrMagnitude > 0.001f && Vector3.Dot(toe, fwd.normalized) < -0.5f;
            if (flipped) fwd = -fwd;
            if (isLive && liveFwd.sqrMagnitude > 0.001f) { fwd = liveFwd; flipped = false; }   // 실제 모습은 플레이어 쪽을 보고 있음
            Report.AppendLine($"[IdentityPortrait] '{id}': 정면 {(flipped ? "발끝 방향으로 뒤집음" : "그대로")} (발끝 {(byToe ? Vector3.Dot(toe, fwd.normalized).ToString("0.00") : "없음")})");
            if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
            fwd.Normalize();
            if (!isLive && Mathf.Abs(entry.extraYaw) > 0.01f) fwd = Quaternion.AngleAxis(entry.extraYaw, Vector3.up) * fwd;
            b = Measure(model);

            // 얼굴·어깨만 (증명사진)
            // (v139) 머리 크기가 캐릭터마다 달라서(인형탈은 머리가 큼) 키 비율 대신 목 뼈 ~ 머리 꼭대기로 맞춤
            float h = entry.height;
            float frameH = h * 0.24f;
            float centerY = b.max.y - frameH * 0.5f + h * 0.01f;
            float neckY = NeckHeight(model.transform);
            if (!float.IsNaN(neckY) && b.max.y - neckY > h * 0.06f && b.max.y - neckY < h * 0.6f)
            {
                float headH = b.max.y - neckY;
                frameH = headH * 1.12f;                       // (v140) 얼굴(머리)만
                centerY = b.max.y + headH * 0.06f - frameH * 0.5f;   // 머리 위 여백 조금
            }
            // (v144) 몸 전체 가운데가 아니라 머리 가운데를 기준으로 (팔·자세 때문에 사진이 한쪽으로 치우치던 것)
            Vector3 hc = HeadCenter(model.transform, b);
            // 정면에서 볼 때 좌우만 머리 기준으로 맞춤 (앞뒤는 상관없음)
            Vector3 look = new(hc.x, centerY, hc.z);
            Report.AppendLine($"[IdentityPortrait] '{id}': 목 높이 {(float.IsNaN(neckY) ? "못 찾음" : (b.max.y - neckY).ToString("0.00") + "m 아래")}, 사진 높이 {frameH:0.00}m");

            var rt = new RenderTexture(300, 380, 16, RenderTextureFormat.ARGB32) { name = "ID Photo " + id, antiAliasing = 2 };
            rt.Create();
            var camGo = new GameObject("ID Photo Camera");
            Camera cam = camGo.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = frameH * 0.5f;
            cam.aspect = 300f / 380f;
            cam.cullingMask = 1 << Layer;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.62f, 0.68f, 0.72f, 1f);   // 증명사진 파란 회색 배경
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 5f;
            cam.targetTexture = rt;
            cam.depth = -100;
            camGo.transform.position = look + fwd * 1.5f;
            camGo.transform.rotation = Quaternion.LookRotation(-fwd, Vector3.up);

            yield return null;          // 한 프레임 찍음
            yield return new WaitForEndOfFrame();

            cam.targetTexture = null;
            Object.Destroy(camGo);
            Object.Destroy(model);
            foreach (Material m in mats) Object.Destroy(m);
            if (cache.TryGetValue(id, out RenderTexture oldRt) && oldRt != null && oldRt != rt) oldRt.Release();
            cache[id] = rt;
            if (isLive) liveShot.Add(id);
            busy.Remove(id);
            Debug.Log($"[IdentityPortrait] '{id}' 1일차 증명사진 찍음");
        }

        public static readonly System.Text.StringBuilder Report = new();

        /// <summary>머리의 좌우 가운데: 목 뼈 위쪽에 있는 메시 부분(머리)의 영역 가운데. 못 구하면 머리/목 뼈 위치</summary>
        private static Vector3 HeadCenter(Transform root, Bounds all)
        {
            Transform neck = null, head = null;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name;
                if (n.Contains("Nub") || n.Contains("End") || n.Contains("end") || n.Contains("Top")) continue;
                if (neck == null && n.Contains("Neck")) neck = t;
                if (head == null && (n == "Head" || n.EndsWith("Head") || n.Contains(" Head") || n.Contains(":Head"))) head = t;
            }
            Transform pick = head != null ? head : neck;
            if (pick == null) return all.center;
            // 머리 메시 영역: 스킨 메시를 지금 자세로 구워서 목 높이 위 꼭짓점들의 가운데
            float cut = (neck != null ? neck : pick).position.y;
            Bounds hb = default; bool any = false;
            foreach (SkinnedMeshRenderer smr in root.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                if (smr.sharedMesh == null) continue;
                var baked = new Mesh();
                try { smr.BakeMesh(baked, true); } catch { Object.Destroy(baked); continue; }
                Vector3[] v = baked.vertices;
                Matrix4x4 l2w = smr.transform.localToWorldMatrix;
                for (int i = 0; i < v.Length; i += 3)
                {
                    Vector3 w = l2w.MultiplyPoint3x4(v[i]);
                    if (w.y < cut) continue;
                    if (!any) { hb = new Bounds(w, Vector3.zero); any = true; } else hb.Encapsulate(w);
                }
                Object.Destroy(baked);
            }
            return any ? hb.center : pick.position;
        }

        /// <summary>목(없으면 머리) 뼈 높이. 못 찾으면 NaN</summary>
        private static float NeckHeight(Transform root)
        {
            Transform neck = null, head = null;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name;
                if (n.Contains("Nub") || n.Contains("End") || n.Contains("end") || n.Contains("Top")) continue;
                if (neck == null && (n.EndsWith("Neck") || n.Contains("Neck"))) neck = t;
                if (head == null && (n.EndsWith("Head") || n == "Head" || n.Contains(" Head") || n.Contains(":Head"))) head = t;
            }
            if (neck != null) return neck.position.y;
            if (head != null) return head.position.y - 0.05f;
            return float.NaN;
        }

        private static Vector3 ToeForward(Transform root, out bool ok)
        {
            Vector3 sum = Vector3.zero; int n = 0; Vector3 first = Vector3.zero;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                string nm = t.name;
                bool toe = nm.Contains("Toe") || nm.Contains("toe");
                if (!toe || nm.Contains("End") || nm.Contains("_end") || nm.Contains("Nub")) continue;
                Transform foot = t.parent;
                if (foot == null) continue;
                Vector3 full = t.position - foot.position;
                Vector3 d = full; d.y = 0f;
                if (d.sqrMagnitude < 1e-6f || d.magnitude < full.magnitude * 0.6f) continue;   // 거의 수평으로 뻗은 발가락만
                d.Normalize();
                if (n > 0 && Vector3.Dot(d, first) < 0.6f) { ok = false; return Vector3.forward; }   // 양발이 다른 쪽이면 못 믿음
                if (n == 0) first = d;
                sum += d; n++;
            }
            ok = n >= 2 && sum.sqrMagnitude > 0.25f;
            return ok ? sum.normalized : Vector3.forward;
        }

        private static Bounds Measure(GameObject go)
        {
            Renderer[] rs = go.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.one);
            Bounds b = rs[0].bounds;
            for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
            return b;
        }
    }
}
