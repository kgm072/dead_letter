using DeadLetter.Player;
using UnityEngine;

namespace DeadLetter.Interaction
{
    /// <summary>
    /// 보이지 않는 상호작용용 충돌 상자: 플레이어 몸은 그냥 통과하고(부딪히지 않음),
    /// 바라보고 상호작용하는 것(레이캐스트)은 그대로 된다.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PassThroughForPlayer : MonoBehaviour
    {
        private void Start()
        {
            FirstPersonController player = FindAnyObjectByType<FirstPersonController>();
            if (player == null || !player.TryGetComponent(out CharacterController cc)) return;
            foreach (Collider c in GetComponents<Collider>())
                if (c != null && c != cc) Physics.IgnoreCollision(cc, c, true);
        }
    }
}

namespace DeadLetter.Interaction
{
    /// <summary>책상·모니터 등에 가려져 있어도 바로 뒤에 있으면 상호작용할 수 있는 대상 (손님 몸 전체)</summary>
    public interface IInteractableThroughObstacles { }
}
