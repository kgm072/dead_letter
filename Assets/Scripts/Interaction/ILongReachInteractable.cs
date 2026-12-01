using UnityEngine;

namespace DeadLetter.Interaction
{
    /// <summary>
    /// 창구 너머 손님처럼 기본 상호작용 거리(3m)보다 멀어도, 그쪽을 바라보면 고를 수 있는 대상.
    /// </summary>
    public interface ILongReachInteractable
    {
        /// <summary>지금 멀리서 고를 수 있는지</summary>
        bool AllowsLongReach { get; }
        /// <summary>바라보는 기준점(월드 좌표)</summary>
        Vector3 AimPoint { get; }
        /// <summary>대상의 대략적인 반경(가까울수록 판정 각도가 넓어짐)</summary>
        float AimRadius { get; }
    }
}
