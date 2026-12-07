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
    ///  - 들어가면 하얀 빛이 아주 강하게 번져서 방 모서리·가장자리가 보이지 않음 (강한 등 + 빛 번짐 + 화면 가장자리 하얗게)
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

            // Do not let the global bloom or white overlay linger in the adjacent workshop.
            k = inside ? Mathf.MoveTowards(k, 1f, Time.deltaTime * 0.7f) : 0f;
            ApplyLight();
        }

        private void Find()
        {
            Renderer floor = null;
            Renderer ceiling = null;
            foreach (Transform t in FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (t.name == "Hidden Room Floor") t.TryGetComponent(out floor);
                if (t.name == "Hidden Room Ceiling") t.TryGetComponent(out ceiling);
                if (t.name == "Hidden Room Door Pivot" && t.TryGetComponent(out HingedDoor d)) door = d;
            }
            // The imported room mesh includes walls and can have a much wider axis-aligned
            // bound than the walkable room. Only the floor footprint may activate the effect.
            if (floor != null)
            {
                Bounds footprint = floor.bounds;
                Vector3 min = footprint.min;
                Vector3 max = footprint.max;
                min.x += 0.08f;
                min.z += 0.08f;
                min.y = footprint.max.y;
                max.x -= 0.08f;
                max.z -= 0.08f;
                max.y = ceiling != null ? Mathf.Max(min.y + 2f, ceiling.bounds.min.y) : min.y + 3.7f;
                room.SetMinMax(min, max);
                roomFound = true;
            }
            if (door == null)
                foreach (HingedDoor d in FindObjectsByType<HingedDoor>(FindObjectsSortMode.None))
                    if (d.name.Contains("Hidden") || d.name.Contains("비밀")) { door = d; break; }
        }

        private void ApplyLight()
        {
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

        private void OnGUI()
        {
            if (k <= 0.001f) return;
            if (edgeTex == null) edgeTex = MakeEdgeTexture();
            GUI.depth = 20;
            Color prev = GUI.color;
            // 가장자리부터 하얗게 번져서 방 모서리가 안 보이게
            GUI.color = new Color(1f, 0.98f, 0.94f, k * (0.92f + 0.05f * Mathf.Sin(Time.time * 2.3f)));
            GUI.DrawTexture(new Rect(-Screen.width * 0.05f, -Screen.height * 0.05f, Screen.width * 1.1f, Screen.height * 1.1f), edgeTex);
            GUI.color = new Color(1f, 0.98f, 0.94f, k * 0.18f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = prev;
        }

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

        private void OnDestroy()
        {
            if (camData != null) camData.renderPostProcessing = camPostBefore;
        }
    }
}
