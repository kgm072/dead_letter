namespace DeadLetter.Interaction
{
    /// <summary>창구 유리벽: 몸은 막지만, 바라보고 상호작용하는 것(손님·물건)은 유리를 통과한다.</summary>
    [UnityEngine.DisallowMultipleComponent]
    public sealed class GlassInteractionPassthrough : UnityEngine.MonoBehaviour, IInteractionRaycastPassthrough
    {
        public bool AllowsInteractionRaycastPassthrough(UnityEngine.MonoBehaviour target) => true;
    }
}
