using UnityEngine;

namespace DeadLetter.Interaction
{
    /// <summary>
    /// (v113) 작은 상호작용 물체(신원 확인 컴퓨터 등)의 '인식 영역'을 넓히는 보이지 않는 판정.
    /// 이 판정을 바라보고 상호작용하면 원래 물체에 그대로 전달한다.
    /// 원래 물체를 지금 쓸 수 없을 때는 판정을 꺼서 다른 상호작용(손님 등)을 가리지 않는다.
    /// (v137) 실제 모델 모양 그대로의 판정(모델 조각마다 하나씩)도 만들 수 있음 → 모델 어디를 봐도 상호작용
    /// </summary>
    public sealed class InteractionReachProxy : MonoBehaviour, IInteractable, IConditionalInteractable, IInteractionPromptProvider
    {
        private MonoBehaviour target;
        private Collider col;

        public static InteractionReachProxy Create(MonoBehaviour target, Vector3 padding) => Create(target, padding, null);

        /// <summary>원래 물체 둘레를 감싸는 상자 판정</summary>
        public static InteractionReachProxy Create(MonoBehaviour target, Vector3 padding, Bounds? extra)
        {
            if (target == null) return null;
            Bounds b = default;
            bool any = false;
            if (extra.HasValue) { b = extra.Value; any = true; }
            foreach (Collider c in target.GetComponentsInChildren<Collider>())
            {
                if (c.isTrigger) continue;
                if (!any) { b = c.bounds; any = true; } else b.Encapsulate(c.bounds);
            }
            foreach (Renderer r in target.GetComponentsInChildren<Renderer>())
            {
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            if (!any) b = new Bounds(target.transform.position, Vector3.one * 0.4f);

            var go = new GameObject(target.name + " (넓힌 인식 영역)");
            go.layer = target.gameObject.layer;
            go.transform.SetPositionAndRotation(b.center, Quaternion.identity);
            var proxy = go.AddComponent<InteractionReachProxy>();
            proxy.target = target;
            var box = go.AddComponent<BoxCollider>();
            box.size = b.size + padding * 2f;
            box.enabled = false;
            proxy.col = box;
            return proxy;
        }

        /// <summary>(v137) 모델 조각(렌더러) 하나의 모양 그대로 판정. 메시를 읽을 수 없으면 그 조각의 회전된 상자</summary>
        public static InteractionReachProxy CreateFor(MonoBehaviour target, Renderer r, float grow = 0f)
        {
            if (target == null || r == null) return null;
            Mesh mesh = r is SkinnedMeshRenderer smr ? smr.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;
            if (mesh == null) return null;
            var go = new GameObject(target.name + " (판정: " + r.name + ")");
            go.layer = target.gameObject.layer;
            go.transform.SetPositionAndRotation(r.transform.position, r.transform.rotation);
            go.transform.localScale = r.transform.lossyScale;
            var proxy = go.AddComponent<InteractionReachProxy>();
            proxy.target = target;
            Collider c = null;
            if (grow <= 0f && (mesh.isReadable || Application.isEditor))
            {
                try
                {
                    var mc = go.AddComponent<MeshCollider>();
                    mc.sharedMesh = mesh;
                    c = mc;
                }
                catch { c = null; }
            }
            if (c == null)
            {
                foreach (MeshCollider old in go.GetComponents<MeshCollider>()) Destroy(old);
                var bc = go.AddComponent<BoxCollider>();
                Vector3 s = r.transform.lossyScale;
                Vector3 pad = new(grow / Mathf.Max(0.0001f, Mathf.Abs(s.x)), grow / Mathf.Max(0.0001f, Mathf.Abs(s.y)), grow / Mathf.Max(0.0001f, Mathf.Abs(s.z)));
                bc.center = mesh.bounds.center;
                bc.size = mesh.bounds.size + pad * 2f;
                c = bc;
            }
            c.enabled = false;
            proxy.col = c;
            return proxy;
        }

        /// <summary>(v137) 어떤 물체(frame)의 로컬 공간 상자로 판정 (책상 모델 속 모니터 부분처럼 회전된 영역)</summary>
        public static InteractionReachProxy CreateLocalBox(MonoBehaviour target, Transform frame, Bounds local, float grow)
        {
            if (target == null || frame == null) return null;
            var go = new GameObject(target.name + " (판정: 모니터 모양)");
            go.layer = target.gameObject.layer;
            go.transform.SetPositionAndRotation(frame.position, frame.rotation);
            go.transform.localScale = frame.lossyScale;
            var proxy = go.AddComponent<InteractionReachProxy>();
            proxy.target = target;
            var bc = go.AddComponent<BoxCollider>();
            Vector3 s = frame.lossyScale;
            Vector3 pad = new(grow / Mathf.Max(0.0001f, Mathf.Abs(s.x)), grow / Mathf.Max(0.0001f, Mathf.Abs(s.y)), grow / Mathf.Max(0.0001f, Mathf.Abs(s.z)));
            bc.center = local.center;
            bc.size = local.size + pad * 2f;
            bc.enabled = false;
            proxy.col = bc;
            return proxy;
        }

        private void Update()
        {
            if (target == null) { Destroy(gameObject); return; }
            bool usable = target.isActiveAndEnabled && (target is not IConditionalInteractable c || c.CanInteract(null));
            if (col != null && col.enabled != usable) col.enabled = usable;
        }

        public static bool IsProxy(MonoBehaviour mb) => mb is InteractionReachProxy;

        public void Interact(GameObject interactor)
        {
            if (target is IInteractable i) i.Interact(interactor);
        }

        public bool CanInteract(GameObject interactor) =>
            target != null && target.isActiveAndEnabled && (target is not IConditionalInteractable c || c.CanInteract(interactor));

        public string GetInteractionPrompt(GameObject interactor) =>
            target is IInteractionPromptProvider p ? p.GetInteractionPrompt(interactor) : string.Empty;
    }
}
