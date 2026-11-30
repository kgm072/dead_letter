using System.Collections.Generic;
using DeadLetter.Interaction;
using DeadLetter.Mail;
using DeadLetter.Player;
using UnityEngine;

namespace DeadLetter.Atmosphere
{
    /// <summary>
    /// 공포 요소 기획서 구현.
    /// 01 방 바꾸기: 창고·탕비실·작업실 문으로 들어갈 때 세 방 중 하나로 보낸다 (창구·히든 방 고정).
    /// 02 복도 너머 얼굴: 방에서 복도로 나올 때 교차로 오른쪽 모퉁이 너머로 얼굴 일부가 보이고,
    ///    교차로까지 2/3 정도 가면 오른쪽 복도 안으로 쑥 숨는다.
    /// 03 전등 깜빡이기: 복도나 창고 안에 있을 때 무작위 간격으로 전등이 깜빡이고 지지직 소리가 난다.
    /// 방 위치는 씬의 'Final Map Visuals' 방 모델에서 자동으로 읽는다.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HorrorEvents : MonoBehaviour
    {
        [Header("01 방 바꾸기")]
        [SerializeField] private bool roomSwapEnabled = true;
        [SerializeField, Min(1)] private int roomSwapFromDay = 3;

        [Header("02 복도 너머 얼굴")]
        [SerializeField] private bool faceEnabled = true;
        [SerializeField, Min(1)] private int faceFromDay = 1;
        [SerializeField, Range(0f, 1f)] private float faceChance = 0.35f;
        [SerializeField] private Material[] faceMaterials;          // 1, 2, 3, 6, 8번
        [SerializeField, Min(0.2f)] private float faceHeight = 1.25f;
        [SerializeField] private float faceCenterY = 1.4f;
        [Tooltip("얼굴이 모퉁이 밖으로 나와 보이는 정도 (m). 클수록 많이 보임")]
        [SerializeField, Range(0f, 1.5f)] private float facePeek = 0.75f;
        [SerializeField, Range(0.1f, 0.95f)] private float faceHideAtProgress = 0.25f;
        [SerializeField, Tooltip("문에서 이 거리(m)만큼 걸어 나오면 얼굴이 숨는다 (복도 비율 기준보다 먼저 오면 이쪽)")]
        private float faceHideAfterMeters = 3f;
        [SerializeField, Min(0.05f)] private float faceHideDuration = 0.18f;

        [Header("03 전등 깜빡이기")]
        [SerializeField] private bool flickerEnabled = true;
        [SerializeField, Min(1)] private int flickerFromDay = 1;
        [SerializeField] private Vector2 flickerInterval = new(8f, 20f);
        [SerializeField] private Vector2 flickerLength = new(0.35f, 0.9f);
        [SerializeField, Range(0f, 1f)] private float flickerVolume = 0.35f;

        [Header("방 바뀔 때 화면 지지직")]
        [SerializeField] private bool swapGlitch = true;
        [SerializeField, Min(0.05f)] private float glitchDuration = 0.45f;

        [Header("맵")]
        [SerializeField, Min(0.5f)] private float corridorHalfWidth = 1.8f;

        private static readonly string[] SwapRooms = { "창고", "탕비실", "작업실" };
        private const string CounterRoom = "창구";
        private const string StorageRoom = "창고";

        private sealed class Room
        {
            public string name;
            public Bounds bounds;
            public Vector3 doorway;   // 복도 끝, 방 입구 가운데 (y = 0)
            public Vector3 inward;    // 복도 → 방 방향
            public bool swappable;
            public HingedDoor door;
            public int lastViaThisDoor;
        }

        private enum Region { Other, Corridor, Room }

        private readonly List<Room> rooms = new();
        private Vector3 hub;
        private float corridorReach;
        private FirstPersonController player;
        private CharacterController playerController;
        private LetterTaskState taskState;
        private bool ready;

        private Region lastRegion = Region.Other;
        private int lastRoom = -1;
        private int entryDoorRoom = -1; // 들어올 때 지난 문 (그 문이 원래 속한 방)

        // 얼굴
        private Transform faceQuad;
        private MeshRenderer faceRenderer;
        private bool faceShowing, faceHiding;
        private int faceFromRoom = -1;
        private float faceWidth, faceHideStart;
        private Vector3 faceBasePos, faceRight;

        // 전등
        private readonly List<Light> corridorLights = new();
        private readonly List<Light> storageLights = new();
        private readonly List<Renderer> corridorFixtures = new();
        private readonly List<Renderer> storageFixtures = new();
        private readonly Dictionary<Light, float> baseIntensity = new();
        private readonly Dictionary<Renderer, float> baseSelf = new();
        private MaterialPropertyBlock block;
        private AudioSource buzz;
        private float nextFlicker = -1f, flickerEnd, nextStep;
        private bool flickering;
        private int flickerZone = -1; // 0 복도, 1 창고
        private static readonly int SelfBrightnessId = Shader.PropertyToID("_SelfBrightness");

        public void Configure(Material[] faces) => faceMaterials = faces;

        // ---------- 개발자 모드(F1)용 ----------
        public static HorrorEvents Instance { get; private set; }
        public bool DebugForceSwap { get; set; }
        public bool DebugAlwaysFace { get; set; }
        public bool Ready => ready;
        public string DebugStatus =>
            !ready ? "공포 요소: 맵을 못 찾아 꺼짐" :
            $"방 바꾸기 {(DebugForceSwap ? "강제 켜짐" : $"{roomSwapFromDay}일차부터")} · 얼굴 {(DebugAlwaysFace ? "항상" : $"{faceChance * 100f:0}%")} · " +
            $"전등 {(flickering ? "깜빡이는 중" : flickerZone == 0 ? "복도 대기" : flickerZone == 1 ? "창고 대기" : "구역 밖")}";

        /// <summary>지금 있는 복도의 방 문 앞으로 옮기고 교차로 모퉁이에 얼굴을 띄운다.</summary>
        public bool DebugShowFace()
        {
            if (!ready || faceMaterials == null || faceMaterials.Length == 0) return false;
            Vector3 d = player.transform.position - hub;
            Vector3 axis = Mathf.Abs(d.x) > Mathf.Abs(d.z) ? new Vector3(Mathf.Sign(d.x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(d.z));
            int best = 0; float bestDot = -2f;
            for (int i = 0; i < rooms.Count; i++)
            {
                float dot = Vector3.Dot(rooms[i].inward, axis);
                if (dot > bestDot) { bestDot = dot; best = i; }
            }
            Room r = rooms[best];
            Vector3 pos = r.doorway - r.inward * 0.8f;
            pos.y = player.transform.position.y;
            bool cc = playerController != null && playerController.enabled;
            if (cc) playerController.enabled = false;
            player.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(-r.inward));
            if (cc) playerController.enabled = true;
            Physics.SyncTransforms();
            lastRegion = Region.Corridor;
            entryDoorRoom = -1;
            TryShowFace(best, true);
            return faceShowing;
        }

        /// <summary>지금 구역(복도/창고)에서 바로 전등을 깜빡이게 한다.</summary>
        public bool DebugFlickerNow()
        {
            if (!ready || flickerZone < 0) return false;
            nextFlicker = Time.time;
            return true;
        }

        private void OnEnable() => Instance = this;

        private void Start()
        {
            player = FindAnyObjectByType<FirstPersonController>();
            if (player != null) playerController = player.GetComponent<CharacterController>();
            taskState = FindAnyObjectByType<LetterTaskState>();
            ready = player != null && ReadRooms();
            if (!ready)
            {
                Debug.LogWarning("[HorrorEvents] 플레이어 또는 방 모델(Final Map Visuals)을 찾지 못해 공포 요소를 끕니다.");
                return;
            }
            CreateFace();
            CollectLights();
            CreateBuzz();
        }

        private int Day => taskState != null ? taskState.CurrentDay : 1;

        // ---------- 맵 읽기 ----------

        private bool ReadRooms()
        {
            Transform visuals = null;
            foreach (Transform t in FindObjectsByType<Transform>(FindObjectsInactive.Include))
                if (t.name == "Final Map Visuals (Visual Only)") { visuals = t; break; }
            if (visuals == null) return false;

            GameObject hall = GameObject.Find("Hall Amber Light");
            hub = hall != null ? new Vector3(hall.transform.position.x, 0f, hall.transform.position.z) : Vector3.zero;

            HingedDoor[] doors = FindObjectsByType<HingedDoor>(FindObjectsInactive.Include);
            foreach (string name in new[] { "창고", "탕비실", "작업실", CounterRoom })
            {
                Transform t = visuals.Find(name);
                if (t == null || !t.TryGetComponent(out Renderer r)) continue;
                Bounds b = r.bounds;
                Vector3 d = b.center - hub;
                Vector3 inward = Mathf.Abs(d.x) > Mathf.Abs(d.z) ? new Vector3(Mathf.Sign(d.x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(d.z));
                float near = inward.x > 0 ? b.min.x - hub.x : inward.x < 0 ? hub.x - b.max.x : inward.z > 0 ? b.min.z - hub.z : hub.z - b.max.z;
                var room = new Room
                {
                    name = name,
                    bounds = b,
                    inward = inward,
                    doorway = hub + inward * near,
                    swappable = System.Array.IndexOf(SwapRooms, name) >= 0
                };
                float best = 3f;
                foreach (HingedDoor door in doors)
                {
                    Vector3 p = door.transform.position; p.y = 0f;
                    float dist = Vector3.Distance(p, room.doorway);
                    if (dist < best) { best = dist; room.door = door; }
                }
                room.lastViaThisDoor = rooms.Count;
                rooms.Add(room);
                corridorReach = Mathf.Max(corridorReach, near + 0.3f);
            }
            return rooms.Count >= 3;
        }

        private Region RegionOf(Vector3 p, out int roomIndex)
        {
            roomIndex = -1;
            for (int i = 0; i < rooms.Count; i++)
            {
                Bounds b = rooms[i].bounds;
                const float shrink = 0.35f;
                if (p.x > b.min.x + shrink && p.x < b.max.x - shrink && p.z > b.min.z + shrink && p.z < b.max.z - shrink)
                {
                    roomIndex = i;
                    return Region.Room;
                }
            }
            Vector3 d = p - hub;
            float w = corridorHalfWidth + 0.25f;
            bool alongX = Mathf.Abs(d.z) <= w && Mathf.Abs(d.x) <= corridorReach;
            bool alongZ = Mathf.Abs(d.x) <= w && Mathf.Abs(d.z) <= corridorReach;
            return alongX || alongZ ? Region.Corridor : Region.Other;
        }

        // ---------- 매 프레임 ----------

        private void Update()
        {
            if (!ready || player == null) return;
            Vector3 p = player.transform.position;
            Region now = RegionOf(p, out int room);

            if (now == Region.Room && lastRegion == Region.Corridor)
            {
                OnEnterRoom(room);
                p = player.transform.position;
                now = RegionOf(p, out room);
                if (now != Region.Room) { now = Region.Room; room = lastRoom; }
            }
            else if (now == Region.Corridor && lastRegion == Region.Room)
            {
                OnExitRoom(lastRoom);
            }

            if (now != Region.Other)
            {
                lastRegion = now;
                if (now == Region.Room) lastRoom = room;
            }

            UpdateFace(p);
            UpdateFlicker(now, room);
        }

        // ---------- 01 방 바꾸기 ----------

        private void OnEnterRoom(int doorRoom)
        {
            HideFaceNow();
            entryDoorRoom = doorRoom;
            lastRoom = doorRoom;
            Room door = rooms[doorRoom];
            if (!door.swappable || !(DebugForceSwap || roomSwapEnabled && Day >= roomSwapFromDay)) return;

            int target = PickRoomFor(doorRoom);
            if (target == doorRoom) return;
            Teleport(rooms[doorRoom], rooms[target]);
            lastRoom = target;
            StartGlitch();
            if (rooms[target].door != null) rooms[target].door.OpenFrom(player.gameObject);
        }

        private int PickRoomFor(int doorRoom)
        {
            var swap = new List<int>();
            for (int i = 0; i < rooms.Count; i++) if (rooms[i].swappable) swap.Add(i);
            int previous = rooms[doorRoom].lastViaThisDoor;
            int pick = previous;
            for (int tries = 0; tries < 30 && pick == previous; tries++)
            {
                // 세 방을 세 문에 하나씩 무작위 배정 → 이번에 들어간 문의 방
                for (int i = swap.Count - 1; i > 0; i--)
                {
                    int j = Random.Range(0, i + 1);
                    (swap[i], swap[j]) = (swap[j], swap[i]);
                }
                int slot = 0;
                for (int i = 0, k = 0; i < rooms.Count; i++)
                    if (rooms[i].swappable) { if (i == doorRoom) slot = k; k++; }
                pick = swap[slot];
            }
            rooms[doorRoom].lastViaThisDoor = pick;
            return pick;
        }

        private void OnExitRoom(int physicalRoom)
        {
            int exitDoor = physicalRoom;
            if (entryDoorRoom >= 0 && entryDoorRoom != physicalRoom && physicalRoom >= 0)
            {
                // 다른 방으로 보내졌던 경우: 들어왔던 문 앞 복도로 돌려보낸다
                Teleport(rooms[physicalRoom], rooms[entryDoorRoom]);
                exitDoor = entryDoorRoom;
                StartGlitch();
            }
            entryDoorRoom = -1;
            if (exitDoor >= 0) TryShowFace(exitDoor);
        }

        private void Teleport(Room from, Room to)
        {
            float yaw = Quaternion.LookRotation(to.inward).eulerAngles.y - Quaternion.LookRotation(from.inward).eulerAngles.y;
            Quaternion turn = Quaternion.Euler(0f, yaw, 0f);
            Transform t = player.transform;
            Vector3 local = t.position - from.doorway;
            float y = t.position.y;
            Vector3 target = to.doorway + turn * new Vector3(local.x, 0f, local.z);
            target.y = y;
            bool cc = playerController != null && playerController.enabled;
            if (cc) playerController.enabled = false;
            t.SetPositionAndRotation(target, turn * t.rotation);
            if (cc) playerController.enabled = true;
            Physics.SyncTransforms();
        }

        // ---------- 02 복도 너머 얼굴 ----------

        private void CreateFace()
        {
            GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            q.name = "Corridor Face";
            if (q.TryGetComponent(out Collider c)) Destroy(c);
            q.transform.SetParent(transform, false);
            faceQuad = q.transform;
            faceRenderer = q.GetComponent<MeshRenderer>();
            faceRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            faceRenderer.receiveShadows = false;
            q.SetActive(false);
        }

        private void TryShowFace(int exitRoom, bool force = false)
        {
            if (faceMaterials == null || faceMaterials.Length == 0) return;
            if (!force && !DebugAlwaysFace && (!faceEnabled || Day < faceFromDay || Random.value > faceChance)) return;
            Material mat = faceMaterials[Random.Range(0, faceMaterials.Length)];
            if (mat == null) return;

            Room r = rooms[exitRoom];
            Vector3 forward = -r.inward;                            // 문 → 교차로
            Vector3 right = Vector3.Cross(Vector3.up, forward);     // 교차로를 바라볼 때 오른쪽
            float w = corridorHalfWidth;
            Texture tex = mat.mainTexture;
            float aspect = tex != null && tex.height > 0 ? (float)tex.width / tex.height : 0.85f;
            faceWidth = faceHeight * aspect;

            Vector3 corner = MeasureCorner(r, forward, right, w);    // 내 복도 오른쪽 벽이 끝나는 모퉁이 (실제 벽을 재서)
            // 그림 오른쪽 끝(벽을 잡은 손)이 모퉁이에 오도록. facePeek = 모퉁이 밖으로 보이는 폭
            float center = -facePeek + faceWidth * 0.5f;
            // 벽 끝보다 살짝 앞(내 복도 쪽)에 세워서 오른쪽(손) 부분은 벽 속에 묻히게 → 벽에서 몸을 내민 모양, 틈 없음
            faceBasePos = corner - forward * 0.12f + right * center;
            faceBasePos.y = faceCenterY;
            faceRight = right;

            faceRenderer.sharedMaterial = mat;
            faceQuad.SetPositionAndRotation(faceBasePos, Quaternion.LookRotation(forward));
            faceQuad.localScale = new Vector3(faceWidth, faceHeight, 1f);
            faceQuad.gameObject.SetActive(true);
            faceShowing = true;
            faceHiding = false;
            faceFromRoom = exitRoom;
            Debug.Log($"[HorrorEvents] 복도 너머 얼굴: {mat.name} ({r.name} 문에서 나옴, 위치 {faceBasePos})");
        }

        /// <summary>
        /// 실제 벽을 따라가며 모퉁이를 찾는다: 내 복도의 오른쪽 벽에 옆으로 광선을 쏘면서 교차로 쪽으로 조금씩 가다가,
        /// 벽이 끊기는 곳(오른쪽 복도가 열리는 곳)이 모퉁이다. 못 찾으면 설정값.
        /// </summary>
        private Vector3 MeasureCorner(Room from, Vector3 forward, Vector3 right, float w)
        {
            const float eye = 1.4f;
            Vector3 start = from.doorway + forward * 0.8f; // 문 앞 복도 가운데
            start.y = eye;
            float total = Vector3.Dot(hub - from.doorway, forward);
            float lateral = -1f, cornerAlong = -1f;
            // 교차로 가까이에서만 찾는다 (복도 중간의 다른 입구, 예: 히든 방 통로를 모퉁이로 착각하지 않게)
            for (float d = Mathf.Max(0f, total - w - 2.2f); d < total + 0.5f; d += 0.1f)
            {
                Vector3 o = start + forward * d;
                bool hit = Physics.Raycast(o, right, out RaycastHit h, w + 1.5f, ~0, QueryTriggerInteraction.Ignore);
                float dist = hit ? h.distance : float.MaxValue;
                if (lateral < 0f)
                {
                    if (hit) lateral = dist; // 처음 만난 오른쪽 벽까지 거리
                    continue;
                }
                if (dist > lateral + 0.4f) { cornerAlong = d; break; } // 벽이 끝남
            }
            Vector3 centerLine = new Vector3(start.x, 0f, start.z);
            if (lateral < 0f || cornerAlong < 0f)
            {
                Vector3 fallback = hub - forward * w + right * w;
                fallback.y = 0f;
                return fallback;
            }
            Vector3 c = centerLine + forward * (cornerAlong - 0.05f) + right * lateral;
            c.y = 0f;
            return c;
        }

        private void UpdateFace(Vector3 p)
        {
            if (!faceShowing) return;
            if (!faceHiding)
            {
                Room r = rooms[faceFromRoom];
                Vector3 forward = -r.inward;
                float total = Vector3.Dot(hub - r.doorway, forward);
                float progress = Vector3.Dot(new Vector3(p.x, 0f, p.z) - r.doorway, forward);
                float hideAt = Mathf.Min(total * Mathf.Min(faceHideAtProgress, 0.25f), faceHideAfterMeters);
                if (total > 0.1f && progress >= hideAt)
                {
                    faceHiding = true;
                    faceHideStart = Time.time;
                }
                return;
            }
            float k = Mathf.Clamp01((Time.time - faceHideStart) / faceHideDuration);
            faceQuad.position = faceBasePos + faceRight * (facePeek + 0.2f) * (k * k);   // 오른쪽 복도 안으로 쑥
            if (k >= 1f) HideFaceNow();
        }

        private void HideFaceNow()
        {
            faceShowing = false;
            faceHiding = false;
            if (faceQuad != null) faceQuad.gameObject.SetActive(false);
        }

        // ---------- 방 바뀔 때 화면 지지직 ----------

        private float glitchStart = -10f;
        private Texture2D glitchTex;
        private Color32[] glitchPixels;
        private System.Random glitchRng = new(11);

        public void StartGlitch()
        {
            if (!swapGlitch) return;
            glitchStart = Time.unscaledTime;
            if (buzz != null && !buzz.isPlaying) { buzz.volume = flickerVolume * 1.4f; buzz.time = Random.Range(0f, 0.8f); buzz.Play(); }
        }

        private void OnGUI()
        {
            float k = (Time.unscaledTime - glitchStart) / glitchDuration;
            if (k < 0f || k > 1f || Event.current.type != EventType.Repaint)
            {
                if (k > 1f && k < 1.2f && buzz != null && buzz.isPlaying && !flickering) buzz.Stop();
                return;
            }
            const int w = 160, h = 90;
            if (glitchTex == null)
            {
                glitchTex = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
                glitchPixels = new Color32[w * h];
            }
            // 노이즈 + 가로 줄무늬, 처음에 강하고 점점 사라짐
            float strength = Mathf.Sin(Mathf.Clamp01(k) * Mathf.PI) * 0.85f + (k < 0.15f ? 0.3f : 0f);
            for (int y = 0; y < h; y++)
            {
                bool band = glitchRng.NextDouble() < 0.12;
                byte bandShift = (byte)(band ? 60 : 0);
                for (int x = 0; x < w; x++)
                {
                    byte v = (byte)glitchRng.Next(0, 200);
                    byte a = (byte)Mathf.Clamp((band ? 0.9f : 0.55f) * strength * 255f * (0.5f + v / 400f), 0, 255);
                    glitchPixels[y * w + x] = new Color32((byte)Mathf.Min(255, v + bandShift), v, (byte)(v * 0.9f), a);
                }
            }
            glitchTex.SetPixels32(glitchPixels);
            glitchTex.Apply(false);
            Color prev = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.55f * strength);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = Color.white;
            float jitter = (float)(glitchRng.NextDouble() - 0.5) * 40f * strength;
            GUI.DrawTexture(new Rect(jitter, 0, Screen.width, Screen.height), glitchTex);
            GUI.color = prev;
        }

        // ---------- 03 전등 깜빡이기 ----------

        private void CollectLights()
        {
            Room storage = rooms.Find(r => r.name == StorageRoom);
            foreach (Light l in FindObjectsByType<Light>(FindObjectsInactive.Exclude))
            {
                if (l.type != LightType.Point && l.type != LightType.Spot) continue;
                Vector3 p = l.transform.position;
                if (storage != null && Inside(storage.bounds, p, 0.2f)) storageLights.Add(l);
                else if (RegionOf(p, out _) == Region.Corridor) corridorLights.Add(l);
                else continue;
                baseIntensity[l] = l.intensity;
            }
            foreach (Renderer r in FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
            {
                Material m = r.sharedMaterial;
                if (m == null || !m.HasProperty(SelfBrightnessId) || m.GetFloat(SelfBrightnessId) <= 0.01f) continue;
                Vector3 p = r.bounds.center;
                if (storage != null && Inside(storage.bounds, p, 0.2f)) storageFixtures.Add(r);
                else if (RegionOf(p, out _) == Region.Corridor) corridorFixtures.Add(r);
                else continue;
                baseSelf[r] = m.GetFloat(SelfBrightnessId);
            }
            block = new MaterialPropertyBlock();
        }

        private static bool Inside(Bounds b, Vector3 p, float pad) =>
            p.x > b.min.x - pad && p.x < b.max.x + pad && p.z > b.min.z - pad && p.z < b.max.z + pad;

        private void CreateBuzz()
        {
            const int rate = 44100;
            int count = (int)(rate * 1.5f);
            var data = new float[count];
            var rng = new System.Random(7);
            bool on = true; int switchAt = 0; float noiseLp = 0f;
            for (int i = 0; i < count; i++)
            {
                if (i >= switchAt)
                {
                    on = rng.NextDouble() < 0.6;
                    switchAt = i + (int)(rate * (0.015 + rng.NextDouble() * 0.07));
                }
                float t = i / (float)rate;
                float hum = Mathf.Sign(Mathf.Sin(2f * Mathf.PI * 120f * t)) * 0.18f + Mathf.Sin(2f * Mathf.PI * 240f * t) * 0.12f;
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                noiseLp = Mathf.Lerp(noiseLp, noise, 0.35f);
                float crackle = rng.NextDouble() < 0.004 ? (float)(rng.NextDouble() * 2.0 - 1.0) : 0f;
                data[i] = on ? (hum + noiseLp * 0.55f + crackle) * 0.8f : crackle * 0.6f + noiseLp * 0.05f;
            }
            AudioClip clip = AudioClip.Create("Light Buzz (지지직)", count, 1, rate, false);
            clip.SetData(data, 0);
            buzz = gameObject.AddComponent<AudioSource>();
            buzz.clip = clip;
            buzz.loop = true;
            buzz.playOnAwake = false;
            buzz.spatialBlend = 0f;
            buzz.volume = flickerVolume;
        }

        private void UpdateFlicker(Region region, int room)
        {
            int zone = -1;
            if (flickerEnabled && Day >= flickerFromDay)
            {
                if (region == Region.Corridor) zone = 0;
                else if (region == Region.Room && lastRoom >= 0 && rooms[lastRoom].name == StorageRoom) zone = 1;
            }

            if (zone != flickerZone)
            {
                StopFlicker();
                flickerZone = zone;
                nextFlicker = zone >= 0 ? Time.time + Random.Range(flickerInterval.x, flickerInterval.y) : -1f;
            }
            if (zone < 0) return;

            if (!flickering && Time.time >= nextFlicker)
            {
                flickering = true;
                flickerEnd = Time.time + Random.Range(flickerLength.x, flickerLength.y);
                nextStep = 0f;
                if (buzz != null) { buzz.volume = flickerVolume; buzz.time = Random.Range(0f, 0.8f); buzz.Play(); }
            }
            if (!flickering) return;

            if (Time.time >= flickerEnd)
            {
                StopFlicker();
                nextFlicker = Time.time + Random.Range(flickerInterval.x, flickerInterval.y);
                return;
            }
            if (Time.time >= nextStep)
            {
                bool dark = Random.value < 0.6f;
                float k = dark ? Random.Range(0.03f, 0.3f) : Random.Range(0.75f, 1f);
                ApplyZone(zone, k);
                if (buzz != null) buzz.volume = flickerVolume * (dark ? 0.6f : 1f);
                nextStep = Time.time + Random.Range(0.03f, 0.11f);
            }
        }

        private void StopFlicker()
        {
            if (flickerZone >= 0) ApplyZone(flickerZone, 1f);
            flickering = false;
            if (buzz != null && buzz.isPlaying) buzz.Stop();
        }

        private void ApplyZone(int zone, float k)
        {
            List<Light> lights = zone == 0 ? corridorLights : storageLights;
            List<Renderer> fixtures = zone == 0 ? corridorFixtures : storageFixtures;
            foreach (Light l in lights)
            {
                if (l == null) continue;
                if (HorrorAtmosphere.ControlsLight(l)) HorrorAtmosphere.SetLightMultiplier(l, k);
                else if (baseIntensity.TryGetValue(l, out float b)) l.intensity = b * k;
            }
            foreach (Renderer r in fixtures)
            {
                if (r == null || !baseSelf.TryGetValue(r, out float b)) continue;
                r.GetPropertyBlock(block);
                block.SetFloat(SelfBrightnessId, b * k);
                r.SetPropertyBlock(block);
            }
        }

        private void OnDisable()
        {
            if (Instance == this) Instance = null;
            StopFlicker();
            HideFaceNow();
        }
    }
}
