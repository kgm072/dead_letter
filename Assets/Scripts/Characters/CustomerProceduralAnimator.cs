using UnityEngine;

namespace DeadLetter.Characters
{
    /// <summary>
    /// 애니메이션 클립 없이 뼈를 직접 돌려서 대기(숨쉬기) / 걷기 / 대화 동작을 만든다.
    /// - 휴머노이드(Tripo: Hips, Left_UpperArm ...)와 3ds Max Biped(Bip001 ...) 뼈대 이름을 모두 지원한다.
    /// - 모델의 Animator에 컨트롤러가 연결되어 있으면 이 스크립트는 아무것도 하지 않고
    ///   Animator 파라미터(Speed, Talking)만 넘겨준다. 나중에 Mixamo 클립으로 바꿀 때 그대로 쓸 수 있다.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CustomerProceduralAnimator : MonoBehaviour
    {
        public enum MotionStyle
        {
            [Tooltip("사람: 팔다리를 앞뒤로 흔들며 걷기")] Human,
            [Tooltip("인형탈: 팔다리는 조금만 움직이고 몸을 좌우로 흔들며 뒤뚱뒤뚱 걷기")] Waddle
        }

        [Header("동작 방식")]
        [SerializeField] private MotionStyle style = MotionStyle.Human;
        [Tooltip("뒤뚱거릴 때 몸이 좌우로 기우는 각도")]
        [SerializeField, Range(0f, 20f)] private float waddleRoll = 8f;

        [Header("움직임 감지")]
        [Tooltip("이동 속도를 잴 기준 Transform. 비워 두면 부모를 쓴다.")]
        [SerializeField] private Transform motionSource;
        [Tooltip("이 속도(m/s) 이상이면 걷기 동작을 100% 재생한다.")]
        [SerializeField, Min(0.05f)] private float fullWalkSpeed = 1.0f;

        [Header("걷기")]
        [Tooltip("한 걸음 주기(왼발+오른발)에 이동하는 거리 = 키 × 이 값")]
        [SerializeField, Range(0.4f, 1.5f)] private float strideByHeight = 0.75f;
        [SerializeField, Range(0f, 45f)] private float legSwing = 26f;
        [SerializeField, Range(0f, 80f)] private float kneeBend = 50f;
        [SerializeField, Range(0f, 45f)] private float armSwing = 20f;

        [Header("대기")]
        [Tooltip("T포즈에서 팔을 수평선 아래로 내리는 각도")]
        [SerializeField, Range(0f, 88f)] private float armDownAngle = 74f;
        [SerializeField, Range(0f, 40f)] private float idleElbowBend = 12f;
        [SerializeField, Range(0f, 6f)] private float breathAngle = 1.6f;
        [Tooltip("팔을 비틀어 엄지가 앞을 향하게(손바닥이 허벅지 쪽을 보게) 하는 정도. 0이면 T포즈 방향 그대로.")]
        [SerializeField, Range(0f, 1f)] private float palmInward = 1f;
        [Tooltip("켜면 손바닥이 아래(바닥)를 보게 한다. 끄면 엄지가 앞을 향하게(손바닥이 몸 쪽) 한다.")]
        [SerializeField] private bool palmDown;
        [Tooltip("T포즈에서 손바닥이 향하는 방향 (x=몸 바깥, y=위, z=앞). 손바닥 아래 모드에서 사용.")]
        [SerializeField] private Vector3 palmNormalHint = new(0f, -1f, 0f);

        private Vector3 leftPalmLocal, rightPalmLocal; // 손 뼈 로컬 공간의 손바닥 방향

        [Header("대화")]
        [SerializeField, Range(0f, 15f)] private float talkNodAngle = 4f;
        [SerializeField, Range(0f, 60f)] private float talkGesture = 28f;

        private enum B
        {
            Hips, Spine, Chest, UpperChest, Neck, Head,
            LUpperArm, LLowerArm, LHand, RUpperArm, RLowerArm, RHand,
            LUpperLeg, LLowerLeg, LFoot, LToes, RUpperLeg, RLowerLeg, RFoot, RToes,
            LThumb, RThumb,
            Count
        }

        private static readonly HumanBodyBones[] HumanMap =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest,
            HumanBodyBones.Neck, HumanBodyBones.Head,
            HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes,
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes,
            HumanBodyBones.LeftThumbProximal, HumanBodyBones.RightThumbProximal
        };

        // 같은 순서. 여러 후보 이름은 '|'로 구분.
        private static readonly string[] NameMap =
        {
            "Hips|Bip001 Pelvis|mixamorig:Hips",
            "Spine|Bip001 Spine|mixamorig:Spine",
            "Chest|Bip001 Spine1|mixamorig:Spine1",
            "UpperChest|Bip001 Spine2|mixamorig:Spine2",
            "Neck|Bip001 Neck|mixamorig:Neck",
            "Head|Bip001 Head|mixamorig:Head",
            "Left_UpperArm|Bip001 L UpperArm|mixamorig:LeftArm",
            "Left_LowerArm|Bip001 L Forearm|mixamorig:LeftForeArm",
            "Left_Hand|Bip001 L Hand|mixamorig:LeftHand",
            "Right_UpperArm|Bip001 R UpperArm|mixamorig:RightArm",
            "Right_LowerArm|Bip001 R Forearm|mixamorig:RightForeArm",
            "Right_Hand|Bip001 R Hand|mixamorig:RightHand",
            "Left_UpperLeg|Bip001 L Thigh|mixamorig:LeftUpLeg",
            "Left_LowerLeg|Bip001 L Calf|mixamorig:LeftLeg",
            "Left_Foot|Bip001 L Foot|mixamorig:LeftFoot",
            "Left_Toes|Bip001 L Toe0|mixamorig:LeftToeBase",
            "Right_UpperLeg|Bip001 R Thigh|mixamorig:RightUpLeg",
            "Right_LowerLeg|Bip001 R Calf|mixamorig:RightLeg",
            "Right_Foot|Bip001 R Foot|mixamorig:RightFoot",
            "Right_Toes|Bip001 R Toe0|mixamorig:RightToeBase",
            "Left_ThumbProximal|Bip001 L Finger0|mixamorig:LeftHandThumb1",
            "Right_ThumbProximal|Bip001 R Finger0|mixamorig:RightHandThumb1"
        };

        private readonly Transform[] bones = new Transform[(int)B.Count];
        private readonly Quaternion[] bindRotations = new Quaternion[(int)B.Count];
        private Vector3 hipsBindLocalPosition;

        // 캐릭터 기준 축 (이 오브젝트의 로컬 공간)
        private Vector3 localRight, localUp, localForward;
        private Vector3 leftToeBindLocal, rightToeBindLocal;

        private Animator animator;
        private bool useAnimatorController;
        private bool initialized;
        private Vector3 baseLocalPosition;
        private float footSurfaceOffset;   // 현재 포즈의 발 뼈와 실제 렌더링된 발바닥 사이 높이
        private Renderer[] modelRenderers;
        private System.Func<Vector3, float> groundHeightAt; // 해당 위치의 실제 바닥 높이
        private float currentFloorY;
        private bool floorInitialized;
        private float height = 1.7f;

        private Vector3 lastSourcePosition;
        private float walkWeight;
        private float talkWeight;
        private float phase;

        private System.Func<bool> isTalking;

        private static readonly int SpeedParam = Animator.StringToHash("Speed");
        private static readonly int TalkingParam = Animator.StringToHash("Talking");

        public bool IsReady => initialized;
        public bool ProceduralPose => initialized && !useAnimatorController;

        // ---------- 물건 들기 / 건네기 / 받기 ----------
        public enum HoldMode { None = 0, OneHand = 1, TwoHands = 2 } // 예전 호출 호환용
        public enum Arm { Right, Left, Both }

        private bool wantRight, wantLeft, wantBoth;      // 오른손 편지 / 왼손 작은 물품 / 두 손 큰 물품
        private float rightW, leftW, bothW;
        private float offerStart = -10f, receiveStart = -10f;
        private Arm offerArm = Arm.Right;
        private const float ReachDuration = 0.9f;

        public void SetHolding(bool rightHand, bool leftHand, bool bothHands)
        {
            wantRight = rightHand; wantLeft = leftHand; wantBoth = bothHands;
        }
        public void SetHolding(HoldMode mode) => SetHolding(mode == HoldMode.OneHand, false, mode == HoldMode.TwoHands);
        public void SetHolding(bool holding) => SetHolding(false, false, holding);
        /// <summary>들고 있는 것을 앞으로 내미는 동작</summary>
        public void PlayOffer(Arm arm) { offerStart = Time.time; offerArm = arm; }
        public void PlayOffer() => PlayOffer(Arm.Right);
        /// <summary>두 손을 앞으로 뻗어 받아 가져오는 동작</summary>
        public void PlayReceive() => receiveStart = Time.time;

        public float HoldWeight => Mathf.Max(Mathf.Max(rightW, leftW), Mathf.Max(bothW, ReachAmount));
        public float RightHoldWeight => Mathf.Max(rightW, bothW);
        public float LeftHoldWeight => Mathf.Max(leftW, bothW);
        public float BothHoldWeight => bothW;
        public HoldMode CurrentHold => bothW > 0.01f ? HoldMode.TwoHands : rightW > 0.01f ? HoldMode.OneHand : HoldMode.None;
        /// <summary>두 손 사이 (큰 물품)</summary>
        public Vector3 HoldPoint { get; private set; }
        /// <summary>오른손 위 편지 자리 (두 손으로 물품을 들 때는 물품 위)</summary>
        public Vector3 LetterPoint { get; private set; }
        /// <summary>왼손 위 작은 물품 자리</summary>
        public Vector3 LeftItemPoint { get; private set; }
        public Quaternion HoldRotation { get; private set; } = Quaternion.identity;
        public Vector3 BodyRight { get; private set; } = Vector3.right;
        public Vector3 BodyForward { get; private set; } = Vector3.forward;

        private float ReachAmount => Mathf.Max(Pulse(offerStart), Pulse(receiveStart));

        private static float Pulse(float start)
        {
            float k = (Time.time - start) / ReachDuration;
            if (k < 0f || k > 1f) return 0f;
            return Mathf.Sin(k * Mathf.PI); // 0 → 1 → 0
        }

        private void UpdateHoldWeights(float dt)
        {
            float speed = dt * 3.5f;
            bothW = Mathf.MoveTowards(bothW, wantBoth ? 1f : 0f, speed);
            rightW = Mathf.MoveTowards(rightW, wantRight && !wantBoth ? 1f : 0f, speed);
            leftW = Mathf.MoveTowards(leftW, wantLeft && !wantBoth ? 1f : 0f, speed);
        }

        // 기본 팔 값에 들기/뻗기 자세를 섞는다
        private void ArmBlend(ref float forwardSwing, ref float elbow, bool waddle, bool rightArm)
        {
            float single = rightArm ? rightW : leftW;   // 한 손으로 쥠
            float both = bothW;                          // 두 손으로 받침
            float hold = Mathf.Max(single, both);

            float offer = Pulse(offerStart);
            if (offerArm == Arm.Right && !rightArm || offerArm == Arm.Left && rightArm) offer = 0f;
            float reach = Mathf.Max(offer, Pulse(receiveStart));

            float a = Mathf.Max(hold, reach);
            if (a <= 0.001f) return;

            // 한 손: 팔은 편하게 내리고 팔꿈치만 굽혀 허리 앞에서 손바닥 위에 올림 / 두 손: 배 앞에서 받침
            float oneSwing = waddle ? 12f : 14f, oneElbow = waddle ? 30f : 70f;
            float twoSwing = waddle ? 22f : 26f, twoElbow = waddle ? 22f : 64f;
            float holdSwing = both >= single ? twoSwing : oneSwing;
            float holdElbow = both >= single ? twoElbow : oneElbow;
            float reachSwing = waddle ? 55f : 68f, reachElbow = waddle ? 8f : 18f;

            float k = hold > 0.001f ? reach : 1f;
            forwardSwing = Mathf.Lerp(forwardSwing, Mathf.Lerp(holdSwing, reachSwing, k), a);
            elbow = Mathf.Lerp(elbow, Mathf.Lerp(holdElbow, reachElbow, k), a);
        }

        private Vector3 PalmPoint(B handBone, B foreBone, Vector3 U, Vector3 F)
        {
            Transform h = bones[(int)handBone], fore = bones[(int)foreBone];
            if (h == null) return transform.position + U * 1.0f + F * 0.3f;
            Vector3 along = fore != null ? (h.position - fore.position).normalized : F;
            // 손바닥 가운데(손목에서 7cm) 바로 위
            return h.position + along * 0.07f + U * 0.025f;
        }

        /// <summary>손바닥이 아래를 보는 큰 장갑 손(인형탈): 편지 윗부분을 장갑 가운데에 끼우고 아래쪽이 밑으로 보이게</summary>
        private Vector3 MittenPoint(B handBone, B foreBone, Vector3 U, Vector3 F)
        {
            Transform h = bones[(int)handBone], fore = bones[(int)foreBone];
            if (h == null) return transform.position + U * 1.0f + F * 0.3f;
            Vector3 along = fore != null ? Vector3.ProjectOnPlane(h.position - fore.position, U).normalized : F;
            if (along.sqrMagnitude < 1e-6f) along = F;
            return h.position + along * 0.12f - U * 0.11f + F * 0.02f;
        }

        public bool PalmDown => palmDown;

        private void UpdateHoldPoint(Vector3 R, Vector3 U, Vector3 F)
        {
            Transform l = bones[(int)B.LHand], r = bones[(int)B.RHand];
            Vector3 p;
            if (l != null && r != null) p = (l.position + r.position) * 0.5f + F * 0.06f;
            else
            {
                Transform chest = bones[(int)B.Chest] != null ? bones[(int)B.Chest] : transform;
                p = chest.position + F * 0.35f - U * 0.15f;
            }
            HoldPoint = p;
            LetterPoint = bothW > 0.5f ? p + U * 0.16f : palmDown ? MittenPoint(B.RHand, B.RLowerArm, U, F) : PalmPoint(B.RHand, B.RLowerArm, U, F);
            LeftItemPoint = PalmPoint(B.LHand, B.LLowerArm, U, F);
            HoldRotation = Quaternion.LookRotation(F, U);
            BodyRight = R;
            BodyForward = F;
        }

        // ---------- 플레이어 쪽으로 고개 돌리기 ----------
        [Header("고개 돌리기")]
        [SerializeField] private bool lookAtPlayer = true;
        [SerializeField, Range(0f, 90f)] private float lookYawLimit = 65f;
        [SerializeField, Range(0f, 45f)] private float lookPitchLimit = 25f;
        [SerializeField, Min(1f)] private float lookDistance = 9f;
        private float lookYaw, lookPitch;

        private void LookAtPlayer(Vector3 R, Vector3 U, Vector3 F)
        {
            Transform head = bones[(int)B.Head], neck = bones[(int)B.Neck];
            if (!lookAtPlayer || head == null) return;
            Camera cam = Camera.main;
            float targetYaw = 0f, targetPitch = 0f;
            if (cam != null)
            {
                Vector3 to = cam.transform.position - head.position;
                Vector3 flat = Vector3.ProjectOnPlane(to, U);
                float yaw = Vector3.SignedAngle(F, flat, U);
                if (to.magnitude < lookDistance && Mathf.Abs(yaw) < 120f)
                {
                    targetYaw = Mathf.Clamp(yaw, -lookYawLimit, lookYawLimit);
                    float pitch = Mathf.Atan2(Vector3.Dot(to, U), flat.magnitude) * Mathf.Rad2Deg;
                    targetPitch = Mathf.Clamp(pitch, -lookPitchLimit, lookPitchLimit);
                }
            }
            float dt = Mathf.Max(Time.deltaTime, 0.0001f);
            lookYaw = Mathf.Lerp(lookYaw, targetYaw, 1f - Mathf.Exp(-dt * 4f));
            lookPitch = Mathf.Lerp(lookPitch, targetPitch, 1f - Mathf.Exp(-dt * 4f));

            Vector3 side = Quaternion.AngleAxis(lookYaw, U) * R;
            Quaternion delta = Quaternion.AngleAxis(-lookPitch, side) * Quaternion.AngleAxis(lookYaw, U);
            // 목에서 한 번에 돌린다: 머리·안경이 목과 함께 통째로 돌아가서 비틀리지 않음
            Transform pivot = neck != null ? neck : head;
            pivot.rotation = delta * pivot.rotation;
        }

        // ---------- 고개로 못 따라가면 몸을 돌림 ----------
        [SerializeField, Range(20f, 90f)] private float bodyTurnStart = 50f;   // 이 각도보다 크면 몸을 돌림
        [SerializeField, Range(0f, 60f)] private float bodyTurnKeepHead = 30f; // 몸을 돌린 뒤 고개가 맡는 각도
        [SerializeField, Min(10f)] private float bodyTurnSpeed = 120f;         // 초당 회전 각도
        private float bodyYaw;
        /// <summary>플레이어 쪽으로 몸을 돌린 만큼의 회전 (들고 있는 물건도 같이 돌리기용)</summary>
        public Quaternion BodyTurn { get; private set; } = Quaternion.identity;
        private Quaternion restLocalRotation;
        private bool restRotationCached;
        private Vector3 turnPivotLocal;   // 몸을 돌릴 때 기준점(골반) — 모델 원점이 몸 중심이 아니어도 제자리에서 돌게

        private void UpdateBodyTurn(float dt)
        {
            if (!restRotationCached)
            {
                restLocalRotation = transform.localRotation;
                restRotationCached = true;
                Transform hips = bones[(int)B.Hips];
                turnPivotLocal = hips != null ? transform.InverseTransformPoint(hips.position) : Vector3.zero;
                turnPivotLocal -= localUp.normalized * Vector3.Dot(turnPivotLocal, localUp.normalized); // 높이는 상관없음
            }
            Vector3 up = transform.parent != null ? transform.parent.TransformDirection(Vector3.up) : Vector3.up;
            Vector3 baseFwd = (transform.parent != null ? transform.parent.rotation : Quaternion.identity) * restLocalRotation * localForward;
            float target = 0f;
            Camera cam = Camera.main;
            if (lookAtPlayer && cam != null && walkWeight < 0.1f)
            {
                Vector3 to = cam.transform.position - transform.position;
                Vector3 flat = Vector3.ProjectOnPlane(to, up);
                if (flat.magnitude < lookDistance)
                {
                    float total = Vector3.SignedAngle(Vector3.ProjectOnPlane(baseFwd, up), flat, up);
                    target = bodyYaw; // 기본: 그대로
                    if (Mathf.Abs(total) > bodyTurnStart)
                        target = total - Mathf.Sign(total) * bodyTurnKeepHead;          // 고개 한계를 넘으면 몸을 돌림
                    else if (Mathf.Abs(total - bodyYaw) > bodyTurnKeepHead)
                        target = total - Mathf.Sign(total - bodyYaw) * bodyTurnKeepHead; // 다시 정면 쪽으로 오면 몸도 따라 돌아옴
                }
            }
            bodyYaw = Mathf.MoveTowardsAngle(bodyYaw, target, bodyTurnSpeed * dt);
            Quaternion turned = restLocalRotation * Quaternion.AngleAxis(bodyYaw, localUp);
            transform.localRotation = turned;
            // 모델 원점이 아니라 골반을 축으로 돈다: 골반 위치가 그대로 있도록 몸 전체를 옮김
            Vector3 sp = Vector3.Scale(transform.localScale, turnPivotLocal);
            transform.localPosition += restLocalRotation * sp - turned * sp;
            Quaternion parentRot = transform.parent != null ? transform.parent.rotation : Quaternion.identity;
            BodyTurn = Quaternion.AngleAxis(bodyYaw, parentRot * restLocalRotation * localUp);
        }

        public MotionStyle Style
        {
            get => style;
            set => style = value;
        }

        public void SetPalmDown(bool enabled, Vector3 bindPalmNormalHint)
        {
            palmDown = enabled;
            if (bindPalmNormalHint.sqrMagnitude > 1e-6f)
                palmNormalHint = bindPalmNormalHint.normalized;
        }

        public float ArmDownAngle
        {
            get => armDownAngle;
            set => armDownAngle = Mathf.Clamp(value, 0f, 88f);
        }

        /// <summary>
        /// 모델 배치(크기, 방향, 바닥 맞춤)가 끝난 뒤 호출한다.
        /// </summary>
        public void Initialize(Transform source, float characterHeight, System.Func<bool> talkingQuery,
            System.Func<Vector3, float> groundQuery = null)
        {
            groundHeightAt = groundQuery;
            floorInitialized = false;
            motionSource = source != null ? source : transform.parent;
            height = Mathf.Max(0.3f, characterHeight);
            isTalking = talkingQuery;

            animator = GetComponentInChildren<Animator>(true);
            useAnimatorController = animator != null && animator.runtimeAnimatorController != null;
            if (animator != null && !useAnimatorController)
                animator.enabled = false; // 빈 Animator가 포즈를 덮어쓰지 않도록

            FindBones();
            for (int i = 0; i < bones.Length; i++)
                if (bones[i] != null)
                    bindRotations[i] = bones[i].localRotation;
            if (bones[(int)B.Hips] != null)
                hipsBindLocalPosition = bones[(int)B.Hips].localPosition;

            BuildCharacterFrame();
            baseLocalPosition = transform.localPosition;
            modelRenderers = GetComponentsInChildren<Renderer>(true);
            footSurfaceOffset = float.NaN;
            lastSourcePosition = motionSource != null ? motionSource.position : transform.position;
            initialized = true;
        }

        public void ResetMotion()
        {
            bodyYaw = 0f;
            if (restRotationCached) transform.localRotation = restLocalRotation;
            restRotationCached = false;
            walkWeight = 0f;
            talkWeight = 0f;
            phase = 0f;
            if (motionSource != null)
                lastSourcePosition = motionSource.position;
        }

        private void FindBones()
        {
            Transform[] all = GetComponentsInChildren<Transform>(true);
            bool human = animator != null && animator.avatar != null && animator.avatar.isValid && animator.avatar.isHuman;
            for (int i = 0; i < bones.Length; i++)
            {
                // 뼈 이름으로 먼저 찾는다 (휴머노이드 자동 매핑이 틀리는 모델이 있어서)
                Transform found = null;
                foreach (string candidate in NameMap[i].Split('|'))
                {
                    foreach (Transform t in all)
                    {
                        if (t.name == candidate) { found = t; break; }
                    }
                    if (found != null) break;
                }
                if (found == null && human)
                    found = animator.GetBoneTransform(HumanMap[i]);
                bones[i] = found;
            }
        }

        private void BuildCharacterFrame()
        {
            Vector3 up = Vector3.up;
            Vector3 right;
            Transform lLeg = bones[(int)B.LUpperLeg], rLeg = bones[(int)B.RUpperLeg];
            Transform lArm = bones[(int)B.LUpperArm], rArm = bones[(int)B.RUpperArm];
            if (lLeg != null && rLeg != null)
                right = rLeg.position - lLeg.position;
            else if (lArm != null && rArm != null)
                right = rArm.position - lArm.position;
            else
                right = transform.right;
            right = Vector3.ProjectOnPlane(right, up).normalized;
            if (right.sqrMagnitude < 0.5f) right = transform.right;
            Vector3 forward = Vector3.Cross(right, up).normalized;

            localRight = transform.InverseTransformDirection(right).normalized;
            localUp = transform.InverseTransformDirection(up).normalized;
            localForward = transform.InverseTransformDirection(forward).normalized;

            leftToeBindLocal = BoneDirLocal(B.LFoot, B.LToes, -up * 0.3f + forward);
            rightToeBindLocal = BoneDirLocal(B.RFoot, B.RToes, -up * 0.3f + forward);

            // T포즈에서의 손바닥 방향을 손 뼈 로컬 공간에 저장 (힌트: x=몸 바깥, y=위, z=앞)
            Vector3 h = palmNormalHint;
            if (bones[(int)B.LHand] != null)
                leftPalmLocal = bones[(int)B.LHand].InverseTransformDirection((-right * h.x + up * h.y + forward * h.z).normalized);
            if (bones[(int)B.RHand] != null)
                rightPalmLocal = bones[(int)B.RHand].InverseTransformDirection((right * h.x + up * h.y + forward * h.z).normalized);
        }

        private Vector3 BoneDirLocal(B from, B to, Vector3 fallbackWorld)
        {
            Transform a = bones[(int)from], b = bones[(int)to];
            Vector3 dir = a != null && b != null ? b.position - a.position : fallbackWorld;
            return transform.InverseTransformDirection(dir.normalized);
        }

        /// <summary>바인드 포즈에서 이 모델의 정면(월드 방향). 방향 맞추기에 쓴다.</summary>
        public static Vector3 EstimateForward(Transform modelRoot)
        {
            Transform l = null, r = null;
            foreach (Transform t in modelRoot.GetComponentsInChildren<Transform>(true))
            {
                if (l == null && (t.name == "Left_UpperLeg" || t.name == "Bip001 L Thigh" || t.name == "mixamorig:LeftUpLeg")) l = t;
                if (r == null && (t.name == "Right_UpperLeg" || t.name == "Bip001 R Thigh" || t.name == "mixamorig:RightUpLeg")) r = t;
            }
            if (l == null || r == null)
                return modelRoot.forward;
            Vector3 right = Vector3.ProjectOnPlane(r.position - l.position, Vector3.up).normalized;
            return Vector3.Cross(right, Vector3.up).normalized;
        }

        private void Update()
        {
            if (!initialized)
                return;

            float dt = Mathf.Max(Time.deltaTime, 0.0001f);
            Vector3 sourcePos = motionSource != null ? motionSource.position : transform.position;
            Vector3 delta = sourcePos - lastSourcePosition;
            delta.y = 0f;
            lastSourcePosition = sourcePos;
            // 순간이동(손님 등장 위치 세팅)은 걷기로 치지 않는다.
            float speed = delta.magnitude > height ? 0f : delta.magnitude / dt;

            float targetWalk = Mathf.Clamp01(speed / fullWalkSpeed);
            walkWeight = Mathf.MoveTowards(walkWeight, targetWalk, dt * 4f);
            bool talking = isTalking != null && isTalking();
            talkWeight = Mathf.MoveTowards(talkWeight, talking ? 1f : 0f, dt * 3f);
            UpdateHoldWeights(dt);

            float cycle = Mathf.Max(0.2f, height * strideByHeight);
            phase += speed / cycle * Mathf.PI * 2f * dt;
            // 멈춰 있을 때는 다리가 모이도록 천천히 위상 진행
            if (speed < 0.05f) phase = Mathf.MoveTowards(phase, Mathf.Round(phase / Mathf.PI) * Mathf.PI, dt * 2f);
            if (phase > 1000f) phase -= Mathf.PI * 2f * 100f;

            if (useAnimatorController && animator != null)
            {
                SetParamIfExists(SpeedParam, speed, AnimatorControllerParameterType.Float);
                SetParamIfExists(TalkingParam, talking ? 1f : 0f, AnimatorControllerParameterType.Bool);
            }
        }

        private void SetParamIfExists(int hash, float value, AnimatorControllerParameterType type)
        {
            foreach (AnimatorControllerParameter p in animator.parameters)
            {
                if (p.nameHash != hash || p.type != type) continue;
                if (type == AnimatorControllerParameterType.Float) animator.SetFloat(hash, value);
                else animator.SetBool(hash, value > 0.5f);
                return;
            }
        }

        private void LateUpdate()
        {
            if (!initialized)
                return;

            float floorY = SampleFloor();

            if (useAnimatorController)
            {
                // 클립 재생 중에는 몸 전체만 바닥 높이에 맞춘다
                transform.localPosition = baseLocalPosition;
                float sourceY = motionSource != null ? motionSource.position.y : 0f;
                transform.position += Vector3.up * (floorY - sourceY);
                return;
            }

            // 1) 바인드 포즈로 되돌리기 (+ 플레이어 쪽으로 몸 돌리기)
            transform.localPosition = baseLocalPosition;
            UpdateBodyTurn(Mathf.Max(Time.deltaTime, 0.0001f));
            for (int i = 0; i < bones.Length; i++)
                if (bones[i] != null)
                    bones[i].localRotation = bindRotations[i];
            if (bones[(int)B.Hips] != null)
                bones[(int)B.Hips].localPosition = hipsBindLocalPosition;

            Vector3 R = transform.TransformDirection(localRight).normalized;
            Vector3 U = transform.TransformDirection(localUp).normalized;
            Vector3 F = transform.TransformDirection(localForward).normalized;
            float t = Time.time;
            float w = walkWeight;
            float s = Mathf.Sin(phase);
            float c = Mathf.Cos(phase);

            // 숨쉬기: 서 있을 때 더 깊게 (대화 중 화면이 멈춘 것처럼 보이지 않게)
            float breath = Mathf.Sin(t * 1.5f) * breathAngle * Mathf.Lerp(1.9f, 1f, w);
            if (style == MotionStyle.Waddle)
            {
                PoseWaddle(R, U, F, t, w, s, c, breath);
                GroundFeet(U, floorY);
                LookAtPlayer(R, U, F);
                UpdateHoldPoint(R, U, F);
                return;
            }

            // 2) 몸통: 숨쉬기 + 걸을 때 약간 앞으로 + 대화 시 고개 끄덕임
            Tilt(B.Spine, R, breath * 0.5f + w * 3f);
            Tilt(B.Chest, R, breath * 0.5f);
            Tilt(B.Hips, U, w * 6f * s); // 골반 비틀기
            Tilt(B.UpperChest, U, -w * 5f * s);
            float nod = Mathf.Sin(t * 7.5f) * talkNodAngle * talkWeight + Mathf.Sin(t * 0.6f) * 1.5f;
            Tilt(B.Head, R, nod);
            Tilt(B.Head, U, Mathf.Sin(t * 0.37f) * 3f * (1f - w));

            // 3) 팔
            float rightBusy = RightHoldWeight, leftBusy = LeftHoldWeight;
            float gesture = talkWeight * (0.6f + 0.4f * Mathf.Sin(t * 2.3f)) * (1f - rightBusy);
            float lSwing = armSwing * w * -s * (1f - leftBusy), lElbow = idleElbowBend + w * 10f * Mathf.Max(0f, -s);
            float rSwing = armSwing * w * s * (1f - rightBusy) + talkGesture * 0.5f * gesture;
            float rElbow = idleElbowBend + w * 10f * Mathf.Max(0f, s) + talkGesture * gesture;
            ArmBlend(ref lSwing, ref lElbow, false, false);
            ArmBlend(ref rSwing, ref rElbow, false, true);
            PoseArm(B.LUpperArm, B.LLowerArm, B.LHand, -R, U, F, lSwing, lElbow, -1f, leftW * 0.9f);
            PoseArm(B.RUpperArm, B.RLowerArm, B.RHand, R, U, F, rSwing, rElbow, -1f, rightW * 0.9f);

            // 4) 다리 (왼다리 = sin, 오른다리 = 반대 위상)
            PoseLeg(B.LUpperLeg, B.LLowerLeg, B.LFoot, B.LToes, leftToeBindLocal, U, F,
                legSwing * w * s, kneeBend * w * Mathf.Max(0f, c) + 3f);
            PoseLeg(B.RUpperLeg, B.RLowerLeg, B.RFoot, B.RToes, rightToeBindLocal, U, F,
                -legSwing * w * s, kneeBend * w * Mathf.Max(0f, -c) + 3f);

            // 5) 디딘 발이 바닥에 닿게 몸 전체 높이 보정
            GroundFeet(U, floorY);
            LookAtPlayer(R, U, F);
            UpdateHoldPoint(R, U, F);
        }

        private void GroundFeet(Vector3 U, float floorY)
        {
            float lowest = LowestFootY();
            if (!float.IsInfinity(lowest))
            {
                // FBX마다 발 뼈 원점과 실제 발바닥의 간격이 다르다. 첫 포즈의
                // 렌더링 경계로 한 번 측정한 뒤, 이후에는 발 뼈를 따라 바닥을 유지한다.
                if (float.IsNaN(footSurfaceOffset))
                {
                    float surfaceY = LowestRenderedY();
                    footSurfaceOffset = float.IsInfinity(surfaceY) ? 0f : lowest - surfaceY;
                }
                transform.position += U * (floorY + footSurfaceOffset - lowest);
            }
        }

        private float LowestRenderedY()
        {
            float y = float.PositiveInfinity;
            if (modelRenderers == null) return y;
            foreach (Renderer r in modelRenderers)
            {
                if (r != null && r.enabled && r.gameObject.activeInHierarchy)
                    y = Mathf.Min(y, r.bounds.min.y);
            }
            return y;
        }

        /// <summary>
        /// 인형탈용 뒤뚱 걷기. 팔다리 가중치가 손/발 뼈에 몰려 있는 모델이라
        /// 팔다리는 작게만 움직이고, 골반을 좌우로 기울여 몸 전체로 걷는 느낌을 낸다.
        /// </summary>
        private void PoseWaddle(Vector3 R, Vector3 U, Vector3 F, float t, float w, float s, float c, float breath)
        {
            // 몸통: 걸음에 맞춰 좌우로 기울기 (발을 디딘 쪽으로), 서 있을 때는 아주 천천히 흔들기
            float roll = w * waddleRoll * s + (1f - w) * Mathf.Sin(t * 1.1f) * 1.5f;
            Tilt(B.Hips, F, roll);
            Tilt(B.Spine, R, breath * 0.6f + w * 2f);

            // 머리: 몸과 반대로 살짝 기울여 균형 + 대화 중에는 갸웃갸웃
            float headTilt = -roll * 0.5f + talkWeight * Mathf.Sin(t * 3.2f) * 7f;
            Tilt(B.Head, F, headTilt);
            Tilt(B.Head, R, Mathf.Sin(t * 0.6f) * 1.5f + talkWeight * Mathf.Sin(t * 6.5f) * talkNodAngle * 0.5f);

            // 팔: 조금만 내리고(옷 꺾임 방지), 몸이 기울 때 바깥으로 살짝 벌어지게
            float gesture = talkWeight * (0.6f + 0.4f * Mathf.Sin(t * 2.6f));
            float leftDown = armDownAngle - w * 5f * Mathf.Max(0f, -s);
            float rightDown = armDownAngle - w * 5f * Mathf.Max(0f, s) - talkGesture * 0.9f * gesture; // 말할 때 오른팔 들기
            float wl = w * 6f * -s, el = 4f, wr = w * 6f * s + 8f * gesture, er = 4f + 10f * gesture;
            ArmBlend(ref wl, ref el, true, false);
            ArmBlend(ref wr, ref er, true, true);
            PoseArm(B.LUpperArm, B.LLowerArm, B.LHand, -R, U, F, wl, el, leftDown);
            PoseArm(B.RUpperArm, B.RLowerArm, B.RHand, R, U, F, wr, er, rightDown);

            // 다리: 보폭 작게, 무릎 조금
            PoseLeg(B.LUpperLeg, B.LLowerLeg, B.LFoot, B.LToes, leftToeBindLocal, U, F,
                legSwing * 0.45f * w * s, kneeBend * 0.4f * w * Mathf.Max(0f, c) + 2f);
            PoseLeg(B.RUpperLeg, B.RLowerLeg, B.RFoot, B.RToes, rightToeBindLocal, U, F,
                -legSwing * 0.45f * w * s, kneeBend * 0.4f * w * Mathf.Max(0f, -c) + 2f);
        }

        private void Tilt(B bone, Vector3 axis, float degrees)
        {
            Transform b = bones[(int)bone];
            if (b == null || Mathf.Abs(degrees) < 0.001f) return;
            b.rotation = Quaternion.AngleAxis(degrees, axis) * b.rotation;
        }

        private static void Aim(Transform bone, Transform child, Vector3 targetDir)
        {
            if (bone == null || child == null) return;
            Vector3 current = child.position - bone.position;
            if (current.sqrMagnitude < 1e-8f || targetDir.sqrMagnitude < 1e-8f) return;
            bone.rotation = Quaternion.FromToRotation(current.normalized, targetDir.normalized) * bone.rotation;
        }

        private static Vector3 BendToward(Vector3 dir, Vector3 toward, float degrees)
        {
            Vector3 perp = Vector3.ProjectOnPlane(toward, dir);
            if (perp.sqrMagnitude < 1e-6f) return dir;
            float r = degrees * Mathf.Deg2Rad;
            return (dir.normalized * Mathf.Cos(r) + perp.normalized * Mathf.Sin(r)).normalized;
        }

        private void PoseArm(B upper, B lower, B hand, Vector3 outward, Vector3 U, Vector3 F,
            float forwardSwingDeg, float elbowDeg, float downDeg = -1f, float palmUp = 0f)
        {
            Transform up = bones[(int)upper], lo = bones[(int)lower], ha = bones[(int)hand];
            if (up == null || lo == null) return;

            float down = (downDeg >= 0f ? downDeg : armDownAngle) * Mathf.Deg2Rad;
            Vector3 armDir = (outward * Mathf.Cos(down) - U * Mathf.Sin(down) + F * 0.08f).normalized;
            armDir = BendToward(armDir, F, forwardSwingDeg);
            Aim(up, lo, armDir);

            // 손바닥 방향: 팔을 내리면 T포즈의 손바닥 방향이 그대로 남아 손바닥이 정면을 보게 된다.
            // 위팔을 축으로 비틀어 엄지가 앞을 향하게(손바닥이 몸 쪽을 보게) 한다.
            Transform thumb = bones[(int)(upper == B.LUpperArm ? B.LThumb : B.RThumb)];
            Vector3 palmLocal = upper == B.LUpperArm ? leftPalmLocal : rightPalmLocal;
            bool usePalm = palmDown && ha != null && palmLocal.sqrMagnitude > 1e-6f;
            if (palmInward > 0f && ha != null && (thumb != null || usePalm))
            {
                Vector3 axis = (lo.position - up.position).normalized;
                Vector3 thumbDir = usePalm
                    ? Vector3.ProjectOnPlane(ha.TransformDirection(palmLocal), axis)
                    : Vector3.ProjectOnPlane(thumb.position - ha.position, axis);
                // palmUp: 물건을 손바닥에 얹을 때 엄지를 바깥으로 → 손바닥이 위를 봄
                Vector3 want = Vector3.ProjectOnPlane(usePalm ? -U : Vector3.Slerp(F, outward, palmUp), axis);
                if (thumbDir.sqrMagnitude > 1e-8f && want.sqrMagnitude > 1e-8f)
                {
                    // 실제 팔처럼 위팔 60%, 아래팔 40%로 나눠 비튼다 (어깨가 꼬이는 것 방지)
                    float twist = Mathf.Clamp(Vector3.SignedAngle(thumbDir, want, axis), -110f, 110f) * palmInward;
                    up.rotation = Quaternion.AngleAxis(twist * 0.6f, axis) * up.rotation;
                }
            }

            if (ha != null)
            {
                Aim(lo, ha, BendToward(armDir, F, elbowDeg));

                if (palmInward > 0f && (thumb != null || usePalm))
                {
                    Vector3 foreAxis = (ha.position - lo.position).normalized;
                    Vector3 thumbDir = usePalm
                        ? Vector3.ProjectOnPlane(ha.TransformDirection(palmLocal), foreAxis)
                        : Vector3.ProjectOnPlane(thumb.position - ha.position, foreAxis);
                    Vector3 want = Vector3.ProjectOnPlane(usePalm ? -U : Vector3.Slerp(F, outward, palmUp), foreAxis);
                    if (thumbDir.sqrMagnitude > 1e-8f && want.sqrMagnitude > 1e-8f)
                    {
                        float rest = Mathf.Clamp(Vector3.SignedAngle(thumbDir, want, foreAxis), -70f, 70f) * palmInward;
                        lo.rotation = Quaternion.AngleAxis(rest, foreAxis) * lo.rotation;
                    }
                }
            }
        }

        private void PoseLeg(B upper, B lower, B foot, B toes, Vector3 toeBindLocal, Vector3 U, Vector3 F,
            float swingDeg, float kneeDeg)
        {
            Transform th = bones[(int)upper], sh = bones[(int)lower], ft = bones[(int)foot], to = bones[(int)toes];
            if (th == null || sh == null) return;

            Vector3 thighDir = BendToward(-U, F, swingDeg);
            if (swingDeg < 0f) thighDir = BendToward(-U, -F, -swingDeg);
            Aim(th, sh, thighDir);

            if (ft != null)
                Aim(sh, ft, BendToward(thighDir, -F, kneeDeg));

            if (ft != null && to != null)
                Aim(ft, to, transform.TransformDirection(toeBindLocal));
        }

        private float SampleFloor()
        {
            Vector3 p = motionSource != null ? motionSource.position : transform.position;
            float target = groundHeightAt != null ? groundHeightAt(p) : p.y;
            if (!floorInitialized)
            {
                currentFloorY = target;
                floorInitialized = true;
            }
            else
            {
                // 문턱 같은 높이 차는 부드럽게 따라간다
                currentFloorY = Mathf.MoveTowards(currentFloorY, target, Time.deltaTime * 1.5f);
            }
            return currentFloorY;
        }

        private float LowestFootY()
        {
            float y = float.PositiveInfinity;
            Transform l = bones[(int)B.LFoot], r = bones[(int)B.RFoot];
            if (l != null) y = Mathf.Min(y, l.position.y);
            if (r != null) y = Mathf.Min(y, r.position.y);
            return y;
        }
    }
}
