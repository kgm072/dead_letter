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
    public sealed partial class HorrorEvents : MonoBehaviour
    {
        [Header("01 방 바꾸기")]
        [SerializeField] private bool roomSwapEnabled = true;
        [SerializeField, Min(1)] private int roomSwapFromDay = 3;
        [Tooltip("문으로 들어갈 때 다른 방으로 보내질 확률")]
        [SerializeField, Range(0f, 1f)] private float roomSwapChance = 0.3f;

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
        private float facePeekUsed = 0.75f;
        private MeshRenderer faceRenderer;
        private bool faceShowing, faceHiding;
        private bool faceStingPlayed;

        /// <summary>얼굴이 카메라 화면 안에 보이고 벽에 가려지지 않았는지</summary>
        private bool FaceOnScreen()
        {
            Camera cam = Camera.main;
            if (cam == null || faceQuad == null) return false;
            Vector3 c = faceQuad.position;
            Vector3 v = cam.WorldToViewportPoint(c);
            if (v.z <= 0.2f || v.z > 30f || v.x < 0.05f || v.x > 0.95f || v.y < 0.05f || v.y > 0.95f) return false;
            Vector3 from = cam.transform.position;
            Vector3 dir = c - from;
            return !Physics.Raycast(from, dir.normalized, dir.magnitude - 0.3f, ~0, QueryTriggerInteraction.Ignore);
        }
        private int faceFromRoom = -1;
        private float lastFaceShownAt = -1000f;
        /// <summary>(v113) 얼굴 확률: 설정값의 1일차 50%, 2일차 70%, 3일차 100% (QA: 너무 많이 나옴)</summary>
        private float FaceChanceToday => faceChance * (Day <= 1 ? 0.5f : Day == 2 ? 0.7f : 1f);
        private float FaceCooldownToday => Day <= 1 ? 150f : Day == 2 ? 110f : 75f;
        // 방에서 나온 뒤 바로가 아니라, 복도 절반쯤 걸어갔을 때 나타남
        private int pendingFaceRoom = -1;
        private float pendingFaceSince;
        private float faceAppearStart;
        private float faceShowProgress;
        private bool faceLeft;   // 왼쪽 모퉁이에서 나오는지 (무작위)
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
            $"방 바꾸기 {(DebugForceSwap ? "강제 켜짐" : $"{roomSwapFromDay}일차부터 {roomSwapChance * 100f:0}%")} · 얼굴 {(DebugAlwaysFace ? "항상" : $"{faceChance * 100f:0}%")} · " +
            $"전등 {(flickering ? "깜빡이는 중" : flickerZone == 0 ? "복도 대기" : flickerZone == 1 ? "창고 대기" : "구역 밖")}\n" + EndlessStatus;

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
            return faceShowing || pendingFaceRoom >= 0;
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
            BlackenOutside();
            RemoveGlassFrames();
            player = FindAnyObjectByType<FirstPersonController>();
            if (player != null) playerController = player.GetComponent<CharacterController>();
            // 방마다 바닥 높이가 조금씩 달라(예: 탕비실) 문턱에서 걸리던 것 → 40cm 턱까지는 그냥 넘어감
            if (playerController != null && playerController.stepOffset < 0.4f) playerController.stepOffset = 0.4f;
            if (player != null && player.GetComponent<PlayerBumpLogger>() == null) player.gameObject.AddComponent<PlayerBumpLogger>();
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
            CreateEndless();
            ReadMapFloor();
        }

        /// <summary>
        /// 맵 밖(하늘)이 파랗게 보이지 않도록 카메라 배경을 검은색으로.
        /// 손님이 들어오며 바깥 문을 열 때 문 밖이 완전히 어둡게 보인다.
        /// </summary>
        /// <summary>창구 유리벽의 검은 틀은 쓰지 않는다 (예전 설정으로 남아 있어도 지움)</summary>
        private static void RemoveGlassFrames()
        {
            foreach (Transform t in FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (t != null && t.name == "Glass Frame" && t.parent != null && t.parent.name == "Counter Glass Wall")
                    Destroy(t.gameObject);
        }

        private static void BlackenOutside()
        {
            foreach (Camera cam in FindObjectsByType<Camera>(FindObjectsInactive.Include))
            {
                if (cam.targetTexture != null || cam.cameraType != CameraType.Game) continue;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
            }
        }

        private int Day => (taskState != null ? taskState : taskState = FindAnyObjectByType<LetterTaskState>()) != null ? taskState.CurrentDay : 1;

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
            UpdateStare();
            UpdateFlicker(now, room);
            UpdateEndless(now, p);
            UpdateSafety();
            UpdateCorridorSound();
            UpdateAnomalies(now, room, p);   // 05 작업 중 / 끝없는 복도 안 이상현상 (v112)

            // 지도 방해: 방 바뀔 때 지지직(이동이 끝나면 바로 풀림) / 끝없는 복도
            MapInterference = Mathf.Max(EndlessHorrorActive ? 1f : 0f, Mathf.Clamp01(SwapGlitchStrength() * 1.5f));
        }

        /// <summary>왼쪽 위 레이더 지도를 가리는 세기 (0 = 정상, 1 = 신호 없음)</summary>
        public static float MapInterference { get; private set; }

        // ---------- 01 방 바꾸기 ----------

        private void OnEnterRoom(int doorRoom)
        {
            pendingFaceRoom = -1;
            HideFaceNow();
            entryDoorRoom = doorRoom;
            lastRoom = doorRoom;
            Room door = rooms[doorRoom];
            // 끝없는 복도(전조·돌입·풀리는 중)와 방 바꾸기가 겹치면 화면이 캄캄한 채 벽 속에 끼던 문제
            // → 끝없는 복도 중에는 방을 바꾸지 않고, 전조·돌입이면 바로 풀어 줌
            if (EndlessBusy)
            {
                if (endlessPhase == EndlessPhase.Precursor || endlessPhase == EndlessPhase.Active) BeginRecover();
                return;
            }
            if (!door.swappable || !(DebugForceSwap || roomSwapEnabled && Day >= roomSwapFromDay)) return;
            if (!DebugForceSwap && Random.value > roomSwapChance) return;   // 매번이 아니라 가끔만

            int target = PickRoomFor(doorRoom);
            if (target == doorRoom) return;
            Teleport(rooms[doorRoom], rooms[target]);
            lastRoom = target;
            DelayEndlessAfterTeleport();
            StartGlitch();
            // 옮겨진 방의 문은 닫힌 채로 (열려 있으면 어색함). 들어올 때 연 원래 문도 바로 닫아 둠
            if (rooms[target].door != null) rooms[target].door.SnapClosed();
            if (door.door != null) door.door.SnapClosed();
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
                if (endlessPhase != EndlessPhase.Idle) ResetEndless();   // 혹시 남아 있던 끝없는 복도 효과는 즉시 정리
                Teleport(rooms[physicalRoom], rooms[entryDoorRoom]);
                DelayEndlessAfterTeleport();
                exitDoor = entryDoorRoom;
                StartGlitch();
            }
            entryDoorRoom = -1;
            if (exitDoor >= 0) TryShowFace(exitDoor);
            if (exitDoor >= 0) TryPlayCorridorSound(exitDoor);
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
            if (!force && !DebugAlwaysFace && (!faceEnabled || Day < faceFromDay || Random.value > FaceChanceToday)) return;
            // (v113) QA: 너무 자주 나옴 → 한 번 나오면 한동안(1일차 150초, 2일차 110초, 3일차 75초) 안 나옴
            if (!force && !DebugAlwaysFace && Time.time - lastFaceShownAt < FaceCooldownToday) return;
            if (faceShowing) return;
            // 바로 띄우지 않고 '예약' → 복도 절반쯤에서 등장 (UpdateFace)
            pendingFaceRoom = exitRoom;
            pendingFaceSince = Time.time;
        }

        private void ShowFace(int exitRoom)
        {
            Material mat = faceMaterials[Random.Range(0, faceMaterials.Length)];
            if (mat == null) return;

            Room r = rooms[exitRoom];
            Vector3 forward = -r.inward;                            // 문 → 교차로
            faceLeft = Random.value < 0.5f;                          // 왼쪽/오른쪽 모퉁이 무작위
            Vector3 right = Vector3.Cross(Vector3.up, forward) * (faceLeft ? -1f : 1f);   // 얼굴이 나올 쪽 (왼쪽이면 뒤집음)
            float w = corridorHalfWidth;
            Texture tex = mat.mainTexture;
            float aspect = tex != null && tex.height > 0 ? (float)tex.width / tex.height : 0.85f;
            faceWidth = faceHeight * aspect;

            Vector3 corner = MeasureCorner(r, forward, right, w);    // 내 복도 오른쪽 벽이 끝나는 모퉁이 (실제 벽을 재서)
            // 그림 오른쪽 끝(벽을 잡은 손)이 모퉁이에 오도록. facePeek = 모퉁이 밖으로 보이는 폭
            // QA: 얼굴이 너무 조금만 보임 → 모퉁이 밖으로 얼굴 폭의 70% 정도가 드러나게 (손 부분은 벽 속에 남김)
            facePeekUsed = Mathf.Clamp(Mathf.Max(facePeek * 1.4f, faceWidth * 0.6f), 0.1f, faceWidth * 0.8f);
            float center = -facePeekUsed + faceWidth * 0.5f;
            // 벽 끝보다 살짝 앞(내 복도 쪽)에 세워서 오른쪽(손) 부분은 벽 속에 묻히게 → 벽에서 몸을 내민 모양, 틈 없음
            // 벽 속에 끼지 않게: 모퉁이 '너머'(옆 복도 쪽)에 세움 → 안 보이는 부분은 벽 모서리가 자연스럽게 가림
            faceBasePos = corner + forward * 0.22f + right * center;
            faceBasePos.y = faceCenterY;
            faceRight = right;

            faceRenderer.sharedMaterial = mat;
            faceQuad.SetPositionAndRotation(faceBasePos, Quaternion.LookRotation(forward));
            // 왼쪽 모퉁이면 그림을 좌우로 뒤집어서 벽 잡은 손이 왼쪽 벽에 오게 (양면 셰이더라 뒤집어도 보임)
            faceQuad.localScale = new Vector3(faceLeft ? -faceWidth : faceWidth, faceHeight, 1f);
            faceQuad.position = faceBasePos + faceRight * (facePeekUsed + 0.2f);   // 벽 뒤에서 시작 → 스윽 내밀기
            faceAppearStart = Time.time;
            faceQuad.gameObject.SetActive(true);
            faceShowing = true;
            faceHiding = false;
            faceStingPlayed = false;
            lastFaceShownAt = Time.time;
            faceFromRoom = exitRoom;
            Debug.Log($"[HorrorEvents] 복도 너머 얼굴: {mat.name} ({r.name} 문에서 나옴, {(faceLeft ? "왼쪽" : "오른쪽")} 모퉁이, 위치 {faceBasePos})");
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
            // 예약된 얼굴: 문에서 교차로까지의 절반쯤 걸어왔을 때 등장
            if (pendingFaceRoom >= 0 && !faceShowing)
            {
                Room pr = rooms[pendingFaceRoom];
                Vector3 pf = -pr.inward;
                float ptotal = Vector3.Dot(hub - pr.doorway, pf);
                float pprog = Vector3.Dot(new Vector3(p.x, 0f, p.z) - new Vector3(pr.doorway.x, 0f, pr.doorway.z), pf);
                if (pprog < -0.6f || Time.time - pendingFaceSince > 60f || EndlessHorrorActive)
                    pendingFaceRoom = -1;                       // 방으로 되돌아감 / 너무 오래 / 무한 복도 중
                else if (ptotal > 0.1f && pprog >= ptotal * 0.5f)
                {
                    int room = pendingFaceRoom;
                    pendingFaceRoom = -1;
                    faceShowProgress = pprog;
                    ShowFace(room);
                }
            }
            if (!faceShowing) return;
            if (!faceStingPlayed && FaceOnScreen())
            {
                faceStingPlayed = true;
                GameSfx.Play2D("GhostAppear", 0.9f);   // 모퉁이 귀신이 처음 보이는 순간
            }
            if (!faceHiding)
            {
                Room r = rooms[faceFromRoom];
                Vector3 forward = -r.inward;
                float total = Vector3.Dot(hub - r.doorway, forward);
                float progress = Vector3.Dot(new Vector3(p.x, 0f, p.z) - r.doorway, forward);
                // 등장 → 모퉁이에서 스윽 내밀기
                float ka = Mathf.Clamp01((Time.time - faceAppearStart) / 0.3f);
                faceQuad.position = faceBasePos + faceRight * (facePeekUsed + 0.2f) * (1f - ka) * (1f - ka);
                // 숨는 시점: 등장 지점에서 2m 이상 더 다가오거나, 모퉁이 2.5m 앞
                float hideAt = Mathf.Min(Mathf.Max(faceShowProgress + 2f, total - 2.5f), total - 0.5f);
                // 진짜 잠깐만: 내민 뒤 0.5초 머물다 바로 숨음 (가까이 가면 그 전에라도)
                bool shortStayOver = Time.time - faceAppearStart > 0.3f + 0.25f;   // 0.3초 내밀고 0.25초 머묾
                // (v113) QA: 옆으로 붙어 나란히 걷거나 다가가서 '만질' 수 있던 것 → 3.5m 안으로 오면 바로 숨음
                Vector3 fq = faceQuad.position; fq.y = p.y;
                bool tooClose = Vector3.Distance(fq, p) < 3.5f;
                if (shortStayOver || tooClose || (total > 0.1f && progress >= hideAt))
                {
                    faceHiding = true;
                    faceHideStart = Time.time;
                }
                return;
            }
            float k = Mathf.Clamp01((Time.time - faceHideStart) / Mathf.Min(faceHideDuration, 0.15f));   // 쑥 빠르게
            faceQuad.position = faceBasePos + faceRight * (facePeekUsed + 0.2f) * (k * k);   // 오른쪽 복도 안으로 쑥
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
        private bool glitchBuzz;   // 지지직 화면 때문에 켠 소리인지

        public void StartGlitch()
        {
            if (!swapGlitch) return;
            glitchStart = Time.unscaledTime;
            PlayGlitchSound();
            if (buzz != null && !buzz.isPlaying) { buzz.volume = flickerVolume * 1.4f; buzz.time = Random.Range(0f, 0.8f); buzz.Play(); glitchBuzz = true; }
        }

        /// <summary>방 바뀔 때 지지직 세기 (0 = 없음). 화면 표시는 HorrorEvents.EndlessCorridor 의 화면 효과 캔버스가 한다.</summary>
        private float SwapGlitchStrength()
        {
            float k = (Time.unscaledTime - glitchStart) / glitchDuration;
            if (k > 1f && glitchBuzz)
            {
                glitchBuzz = false;
                if (buzz != null && buzz.isPlaying && !flickering) buzz.Stop();   // 지지직이 끝나면 소리도 끝
            }
            if (k < 0f || k > 1f) return 0f;
            return Mathf.Sin(Mathf.Clamp01(k) * Mathf.PI) * 0.85f + (k < 0.15f ? 0.3f : 0f);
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

        private AudioSource glitchSfx;
        private static AudioClip glitchClip;

        /// <summary>화면이 지지직거릴 때 나는 소리: 짧은 잡음 터짐 + 낮게 떨어지는 울림</summary>
        private void PlayGlitchSound()
        {
            if (glitchSfx == null)
            {
                glitchSfx = gameObject.AddComponent<AudioSource>();
                glitchSfx.playOnAwake = false;
                glitchSfx.spatialBlend = 0f;
            }
            glitchClip ??= MakeGlitchClip();
            glitchSfx.pitch = Random.Range(0.9f, 1.1f);
            glitchSfx.PlayOneShot(glitchClip, 0.75f);
        }

        private static AudioClip MakeGlitchClip()
        {
            const int rate = 44100;
            int n = (int)(rate * 0.75f);
            var d = new float[n];
            var rng = new System.Random(31);
            float lp = 0f, held = 0f;
            int holdLeft = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate;
                // 잘게 끊기는 디지털 잡음 (샘플을 잠깐씩 붙잡아 거칠게)
                if (holdLeft-- <= 0) { held = (float)(rng.NextDouble() * 2.0 - 1.0); holdLeft = rng.Next(1, 40); }
                lp = Mathf.Lerp(lp, held, 0.5f);
                bool gate = Mathf.Sin(t * 2f * Mathf.PI * 23f) + (float)rng.NextDouble() * 0.6f > 0.1f;
                float noise = gate ? lp : lp * 0.15f;
                float noiseEnv = Mathf.Clamp01(t / 0.01f) * Mathf.Exp(-t * 5.5f);
                // 낮게 떨어지는 울림
                float f = Mathf.Lerp(140f, 45f, Mathf.Clamp01(t / 0.6f));
                float tone = Mathf.Sin(2f * Mathf.PI * f * t) * Mathf.Exp(-t * 3.2f) * Mathf.Clamp01(t / 0.02f);
                d[i] = Mathf.Clamp(noise * noiseEnv * 0.8f + tone * 0.55f, -1f, 1f);
            }
            AudioClip c = AudioClip.Create("Room Swap Glitch", n, 1, rate, false);
            c.SetData(d, 0);
            return c;
        }

        /// <summary>형광등 깜빡일 때 '지지직' 소리 (게임·타이틀 화면이 같이 씀)</summary>
        public static AudioClip CreateLightBuzzClip()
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
            return clip;
        }

        private void CreateBuzz()
        {
            AudioClip clip = CreateLightBuzzClip();
            buzz = gameObject.AddComponent<AudioSource>();
            buzz.clip = clip;
            buzz.loop = true;
            buzz.playOnAwake = false;
            buzz.spatialBlend = 0f;
            buzz.volume = flickerVolume;
        }

        private void UpdateFlicker(Region region, int room)
        {
            if (EndlessBusy)
            {
                // 끝없는 복도 중에는 깜빡임을 멈춘다 (복도 등은 끝없는 복도가 직접 끈다)
                if (flickering) { flickering = false; if (buzz != null && buzz.isPlaying && !glitchBuzz) buzz.Stop(); }
                flickerZone = -1;
                return;
            }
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
            ResetEndless();
            StopFlicker();
            HideFaceNow();
            StopCorridorSound();
        }
    }
}
