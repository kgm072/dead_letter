using UnityEngine;
using UnityEngine.InputSystem;
using DeadLetter.UI;

namespace DeadLetter.Player
{
    [RequireComponent(typeof(CharacterController))]
    public sealed class FirstPersonController : MonoBehaviour
    {
        [SerializeField] private Transform viewPivot;
        [SerializeField, Min(0.1f)] private float moveSpeed = 4.5f;
        [SerializeField, Min(0.1f)] private float gravity = 20f;
        [SerializeField, Min(0.01f)] private float lookSensitivity = 0.08f;
        [SerializeField, Range(1f, 89f)] private float lookLimit = 80f;

        private CharacterController characterController;
        private float pitch;
        private float verticalSpeed;
        private bool cursorLocked;
        private bool inputEnabled = true;
        private bool movementLocked;

        public bool InputEnabled => inputEnabled;
        /// <summary>대화 중: 둘러보기(마우스)는 되고 걷기만 막힘, 커서는 숨김</summary>
        public bool MovementLocked => movementLocked;

        public void SetMovementLocked(bool locked)
        {
            movementLocked = locked;
            if (locked && inputEnabled) LockCursor();
        }
        public bool CursorLocked => cursorLocked;

        // ── 대화 중 시선: 민원인 쪽으로 부드럽게 돌린 뒤, 그 주변(좌우 40°, 위아래 25°)만 둘러볼 수 있게 ──
        private bool hasLookFocus;
        private Vector3 lookFocus;
        private float lookFocusStart;
        private const float FocusYawRange = 40f, FocusPitchRange = 25f, FocusTurnTime = 0.45f;

        public void SetLookFocus(Vector3 worldPoint)
        {
            if (!hasLookFocus) lookFocusStart = Time.unscaledTime;
            hasLookFocus = true;
            lookFocus = worldPoint;
        }

        public void ClearLookFocus() => hasLookFocus = false;

        /// <summary>마우스 감도 (0~1, 설정 메뉴용)</summary>
        public void SetSensitivity01(float value01) => lookSensitivity = Mathf.Lerp(0.025f, 0.18f, Mathf.Clamp01(value01));

        /// <summary>일시정지 메뉴가 닫힐 때 다시 조작 가능하게</summary>
        public void ResumeFromPause() { if (inputEnabled) LockCursor(); }

        private void ApplyLookFocus()
        {
            if (!hasLookFocus) return;
            Vector3 eye = viewPivot != null ? viewPivot.position : transform.position + Vector3.up * 1.6f;
            Vector3 to = lookFocus - eye;
            Vector3 flat = new(to.x, 0f, to.z);
            if (flat.sqrMagnitude < 0.0001f) return;
            float targetYaw = Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg;
            float targetPitch = -Mathf.Atan2(to.y, flat.magnitude) * Mathf.Rad2Deg;
            float yaw = transform.eulerAngles.y;

            float t = (Time.unscaledTime - lookFocusStart) / FocusTurnTime;
            if (t < 1f)
            {
                // 처음 잠깐: 민원인 쪽으로 돌림
                float k = Mathf.Clamp01(Time.deltaTime / Mathf.Max(0.01f, FocusTurnTime * (1f - t)));
                yaw = Mathf.LerpAngle(yaw, targetYaw, k);
                pitch = Mathf.Lerp(pitch, targetPitch, k);
            }
            // 그다음: 민원인 주변만 둘러보기
            float dy = Mathf.Clamp(Mathf.DeltaAngle(targetYaw, yaw), -FocusYawRange, FocusYawRange);
            yaw = targetYaw + dy;
            pitch = Mathf.Clamp(pitch, targetPitch - FocusPitchRange, targetPitch + FocusPitchRange);
            pitch = Mathf.Clamp(pitch, -lookLimit, lookLimit);
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            if (viewPivot != null)
                viewPivot.localRotation = Quaternion.Euler(pitch, 0f, 0f);
        }

        private void Awake()
        {
            characterController = GetComponent<CharacterController>();
            if (!TryGetComponent(out PlayerFootsteps _)) gameObject.AddComponent<PlayerFootsteps>();   // 발소리
            if (PlayerPrefs.HasKey(MainMenuController.MouseSensitivityPreference))
                lookSensitivity = Mathf.Lerp(0.025f, 0.18f, PlayerPrefs.GetFloat(MainMenuController.MouseSensitivityPreference));
            LockCursor();
        }

        private void Update()
        {
            Keyboard keyboard = Keyboard.current;
            Mouse mouse = Mouse.current;
            if (keyboard == null || mouse == null)
                return;

            if (!inputEnabled)
                return;

            // 일시정지(설정) 메뉴가 열려 있으면 아무것도 하지 않음 — 메뉴가 커서·시간을 관리
            if (InGamePauseMenu.IsOpen)
                return;

            if (keyboard.escapeKey.wasPressedThisFrame)
            {
                // QA: ESC → 설정 메뉴. 다른 창(도장 고르기·전표 등)이 ESC 를 쓰는 중이면 그 창이 먼저 닫힘
                // 같은 ESC 로 다른 창(신원 조회·작업대)을 막 닫은 프레임에는 열지 않음
                if (Time.frameCount > inputEnabledFrame + 1 && InGamePauseMenu.CanOpenNow())
                {
                    InGamePauseMenu.Open(this);
                    return;
                }
            }
            else if (!cursorLocked && mouse.leftButton.wasPressedThisFrame)
                LockCursor();

            if (cursorLocked)
            {
                ReadLook(mouse);
                ApplyLookFocus();
                Move(keyboard);
            }
            else if (movementLocked)
            {
                // 대화 중에는 커서를 다시 숨긴다 (ESC 로 풀었더라도 클릭 없이)
                LockCursor();
            }
        }

        private void ReadLook(Mouse mouse)
        {
            Vector2 delta = mouse.delta.ReadValue();
            transform.Rotate(Vector3.up, delta.x * lookSensitivity, Space.World);

            pitch = Mathf.Clamp(pitch - delta.y * lookSensitivity, -lookLimit, lookLimit);
            if (viewPivot != null)
                viewPivot.localRotation = Quaternion.Euler(pitch, 0f, 0f);
        }

        private void Move(Keyboard keyboard)
        {
            Vector2 input = Vector2.zero;
            if (movementLocked) { ApplyGravityOnly(); return; }
            if (keyboard.wKey.isPressed) input.y += 1f;
            if (keyboard.sKey.isPressed) input.y -= 1f;
            if (keyboard.dKey.isPressed) input.x += 1f;
            if (keyboard.aKey.isPressed) input.x -= 1f;
            input = Vector2.ClampMagnitude(input, 1f);

            if (characterController.isGrounded && verticalSpeed < 0f)
                verticalSpeed = -2f;
            verticalSpeed -= gravity * Time.deltaTime;
            Vector3 planar = (transform.right * input.x + transform.forward * input.y) * moveSpeed;
            Vector3 velocity = planar + Vector3.up * verticalSpeed;
            characterController.Move(velocity * Time.deltaTime);
        }

        private void ApplyGravityOnly()
        {
            if (characterController.isGrounded && verticalSpeed < 0f)
                verticalSpeed = -2f;
            verticalSpeed -= gravity * Time.deltaTime;
            characterController.Move(Vector3.up * verticalSpeed * Time.deltaTime);
        }

        private void LockCursor()
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            cursorLocked = true;
        }

        private void UnlockCursor()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            cursorLocked = false;
        }

        private int inputEnabledFrame = -10;

        public void SetInputEnabled(bool enabled)
        {
            if (enabled && !inputEnabled) inputEnabledFrame = Time.frameCount;
            inputEnabled = enabled;
            if (enabled)
                LockCursor();
            else
                UnlockCursor();
        }
    }
}
