using DeadLetter.Interaction;
using DeadLetter.Player;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace DeadLetter.Atmosphere
{
    /// <summary>
    /// 비밀의 방 연출:
    ///  - 문을 열면 바로 방이 하얗게 빛남 (강한 등 + 빛 번짐). 화면 하얀 필터는 없음 (UI 는 그대로)
    ///    방 모델·책상·편지는 조명과 상관없이 스스로 밝게 빛나서(그림자 없음) 벽 모서리 그림자가 생기지 않음 (v103)
    ///    방 껍데기는 텍스처 없는 흰색 한 가지로 바뀌고, 모서리에 회색 띠를 그리는 SSAO 를 이 방에서만 끔 (v105)
    ///  - 완전히 들어가면 문이 닫히고 잠김. 다시는 문과 상호작용할 수 없음 (탈출 불가)
    /// 게임 시작 때 스스로 생기며 씬 수정은 필요 없다.
    /// </summary>
    public sealed class HiddenRoomAmbience : MonoBehaviour
    {
        private Bounds room;
        private bool roomFound;
        private float nextScan;
        private Transform player;
        private HingedDoor door;
        private bool sealedIn;
        private float k;                 // 0 = 밖, 1 = 안 (빛 세기)
        private Light glow;
        private Volume volume;
        private UniversalAdditionalCameraData camData;
        private bool camPostBefore;
        private Texture2D edgeTex;
        // 방 모델·책상·편지가 조명 그림자 없이 스스로 밝게 빛나게 (벽 모서리 그림자가 안 보이게)
        private readonly System.Collections.Generic.List<Renderer> roomRenderers = new();
        private MaterialPropertyBlock mpb;
        private static readonly int SelfBrightnessId = Shader.PropertyToID("_SelfBrightness");
        private float appliedSelf = -1f;
        // 방 껍데기(벽·바닥·천장)는 텍스처 대신 한 가지 흰색으로 → 면이 바뀌는 모서리가 구분되지 않음
        private Renderer shell;
        private Texture shellTex;
        private bool shellFlat;
        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        // 화면 공간 그림자(SSAO): 모서리마다 회색 띠를 그림 → 이 방에 있는 동안만 끔
        private readonly System.Collections.Generic.List<ScriptableRendererFeature> ssaoOff = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (FindAnyObjectByType<HiddenRoomAmbience>() != null) return;
            var go = new GameObject("Hidden Room Ambience");
            DontDestroyOnLoad(go);
            go.AddComponent<HiddenRoomAmbience>();
            SceneManager.sceneLoaded += (s, m) =>
            {
                var a = FindAnyObjectByType<HiddenRoomAmbience>();
                if (a != null) a.ResetForScene();
            };
        }

        private void ResetForScene()
        {
            roomFound = false; sealedIn = false; k = 0f; player = null; door = null; nextScan = 0f;
            RestoreSsao();
            roomRenderers.Clear(); appliedSelf = -1f; shell = null; shellTex = null; shellFlat = false;
            if (glow != null) Destroy(glow.gameObject);
            if (volume != null) Destroy(volume.gameObject);
            glow = null; volume = null; camData = null;
        }

        private void Update()
        {
            if (!roomFound)
            {
                if (Time.unscaledTime < nextScan) return;
                nextScan = Time.unscaledTime + 1f;
                Find();
                if (!roomFound) return;
            }
            if (player == null)
            {
                FirstPersonController c = FindAnyObjectByType<FirstPersonController>();
                if (c == null) return;
                player = c.transform;
            }

            Vector3 p = player.position;
            bool inside = p.x > room.min.x && p.x < room.max.x && p.z > room.min.z && p.z < room.max.z;
            // 문턱을 넘어 충분히 들어오면 문을 닫고 영원히 잠금
            Bounds deep = room; deep.Expand(new Vector3(-1.6f, 0f, -1.6f));
            if (!sealedIn && door != null && p.x > deep.min.x && p.x < deep.max.x && p.z > deep.min.z && p.z < deep.max.z)
            {
                sealedIn = true;
                door.SealShut();
                Debug.Log("[HiddenRoom] 비밀의 방에 들어옴 → 문 닫힘·잠김 (탈출 불가)");
            }

            // 문이 열리는 순간(또는 안에 있으면) 바로 하얗게 — 서서히 번지지 않음 (v106)
            bool doorOpen = door != null && door.IsOpenOrMoving;
            k = inside || doorOpen ? 1f : Mathf.MoveTowards(k, 0f, Time.deltaTime * 4f);
            ApplyLight();
        }

        private void Find()
        {
            foreach (Transform t in FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (t.name == "비밀의방" && t.TryGetComponent(out Renderer r)) { room = r.bounds; roomFound = true; }
                if (t.name == "Hidden Room Door Pivot" && t.TryGetComponent(out HingedDoor d)) door = d;
            }
            if (!roomFound)
                foreach (Transform t in FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    if (t.name == "Hidden Room Floor" && t.TryGetComponent(out Renderer r))
                    {
                        room = r.bounds; room.Expand(new Vector3(0f, 6f, 0f)); roomFound = true;
                    }
            if (door == null)
                foreach (HingedDoor d in FindObjectsByType<HingedDoor>(FindObjectsSortMode.None))
                    if (d.name.Contains("Hidden") || d.name.Contains("비밀")) { door = d; break; }
            if (roomFound) CollectRoomRenderers();
        }

        /// <summary>비밀의 방 안에 있는 보이는 물체 (방 모델·책상·편지 등, 문 제외)</summary>
        private void CollectRoomRenderers()
        {
            roomRenderers.Clear();
            Bounds inner = room;
            inner.Expand(new Vector3(-0.3f, 0f, -0.3f));
            foreach (Renderer r in FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (r is ParticleSystemRenderer || r.GetComponentInParent<HingedDoor>() != null) continue;
                if (r.GetComponentInParent<FirstPersonController>() != null) continue;
                bool isRoom = r.name == "비밀의방";
                if (isRoom)
                {
                    shell = r;
                    Material sm = r.sharedMaterial;
                    shellTex = sm != null && sm.HasProperty(BaseMapId) ? sm.GetTexture(BaseMapId) : null;
                }
                Vector3 c = r.bounds.center;
                bool inside = c.x > inner.min.x && c.x < inner.max.x && c.z > inner.min.z && c.z < inner.max.z && c.y > room.min.y - 0.5f && c.y < room.max.y + 0.5f;
                if (isRoom || inside) roomRenderers.Add(r);
            }
        }

        private void ApplySelfBrightness(float v)
        {
            if (Mathf.Abs(v - appliedSelf) < 0.01f) return;
            appliedSelf = v;
            mpb ??= new MaterialPropertyBlock();
            foreach (Renderer r in roomRenderers)
            {
                if (r == null) continue;
                r.GetPropertyBlock(mpb);
                mpb.SetFloat(SelfBrightnessId, v);
                if (r == shell)
                {
                    // 반쯤 들어오면 방 껍데기를 텍스처 없는 따뜻한 흰색 한 가지로 (모서리·이음매가 안 보임)
                    bool flat = v > 0.5f;
                    if (flat)
                    {
                        mpb.SetTexture(BaseMapId, Texture2D.whiteTexture);
                        mpb.SetColor(BaseColorId, new Color(1f, 0.985f, 0.95f, 1f));
                    }
                    else if (shellFlat)
                    {
                        if (shellTex != null) mpb.SetTexture(BaseMapId, shellTex);
                        mpb.SetColor(BaseColorId, r.sharedMaterial != null && r.sharedMaterial.HasProperty(BaseColorId) ? r.sharedMaterial.GetColor(BaseColorId) : Color.white);
                    }
                    shellFlat = flat;
                }
                r.SetPropertyBlock(mpb);
            }
        }

        private void ApplyLight()
        {
            ApplySelfBrightness(1f);  // 방은 항상 그림자 없이 고르게 밝음 (문을 열면 처음부터 하얗게 보임)
            if (k > 0.05f) DisableSsao(); else RestoreSsao();
            if (k <= 0.001f)
            {
                if (glow != null) glow.enabled = false;
                if (volume != null) volume.weight = 0f;
                if (camData != null) { camData.renderPostProcessing = camPostBefore; camData = null; }
                return;
            }

            if (glow == null)
            {
                var g = new GameObject("Hidden Room Glow");
                glow = g.AddComponent<Light>();
                glow.type = LightType.Point;
                glow.color = new Color(1f, 0.97f, 0.9f);
                glow.shadows = LightShadows.None;
            }
            glow.enabled = true;
            glow.transform.position = new Vector3(room.center.x, Mathf.Min(room.max.y - 0.4f, room.min.y + 2.4f), room.center.z);
            glow.range = Mathf.Max(room.size.x, room.size.z) * 1.1f + 2f;
            glow.intensity = 9f * k * (0.94f + 0.06f * Mathf.Sin(Time.time * 7f));

            // 빛 번짐 (URP Bloom) — 카메라 후처리가 꺼져 있으면 이 방에 있는 동안만 켬
            if (volume == null)
            {
                var vg = new GameObject("Hidden Room Bloom");
                volume = vg.AddComponent<Volume>();
                volume.isGlobal = true;
                volume.priority = 50f;
                var profile = ScriptableObject.CreateInstance<VolumeProfile>();
                Bloom bloom = profile.Add<Bloom>(true);
                bloom.intensity.Override(6f);
                bloom.threshold.Override(0.6f);
                bloom.scatter.Override(0.85f);
                bloom.tint.Override(new Color(1f, 0.97f, 0.9f));
                ColorAdjustments ca = profile.Add<ColorAdjustments>(true);
                ca.postExposure.Override(1.2f);
                volume.sharedProfile = profile;
            }
            volume.weight = k;
            Camera cam = Camera.main;
            if (camData == null && cam != null && cam.TryGetComponent(out UniversalAdditionalCameraData data))
            {
                camData = data;
                camPostBefore = data.renderPostProcessing;
                data.renderPostProcessing = true;
            }
        }

        // (v106: 화면 전체에 씌우던 하얀 필터는 뺌 — UI 가 하얗게 바래지 않게)

        private static Texture2D MakeEdgeTexture()
        {
            const int n = 256;
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f;
                    float r = Mathf.Sqrt(u * u * 0.85f + v * v);       // 가로로 살짝 넓은 타원
                    float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.28f, 0.95f, r));
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255));
                }
            t.SetPixels32(px);
            t.Apply(false);
            return t;
        }

        /// <summary>URP 렌더러의 SSAO(화면 공간 주변광 가림) 기능을 잠시 끔 — 끝나면 반드시 되돌림</summary>
        private void DisableSsao()
        {
            if (ssaoOff.Count > 0) return;
            var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (asset == null) return;
            var field = typeof(UniversalRenderPipelineAsset).GetField("m_RendererDataList",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            if (field?.GetValue(asset) is not ScriptableRendererData[] list) return;
            foreach (ScriptableRendererData data in list)
            {
                if (data == null) continue;
                foreach (ScriptableRendererFeature f in data.rendererFeatures)
                    if (f != null && f.isActive && f.GetType().Name.Contains("ScreenSpaceAmbientOcclusion"))
                    {
                        f.SetActive(false);
                        ssaoOff.Add(f);
                    }
            }
        }

        private void RestoreSsao()
        {
            foreach (ScriptableRendererFeature f in ssaoOff)
                if (f != null) f.SetActive(true);
            ssaoOff.Clear();
        }

        private void OnApplicationQuit() => RestoreSsao();
        private void OnDisable() => RestoreSsao();

        private void OnDestroy()
        {
            RestoreSsao();
            if (camData != null) camData.renderPostProcessing = camPostBefore;
        }
    }
}
