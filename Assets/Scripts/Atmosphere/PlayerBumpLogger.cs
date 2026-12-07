using UnityEngine;

namespace DeadLetter.Atmosphere
{
    /// <summary>
    /// 진단용: 플레이어 몸이 바닥이 아닌 물체(벽·턱·모서리)에 부딪히면 Console 에 이름을 찍는다 (같은 물체는 2초에 한 번).
    /// "[걸림] 'xxx' 에 부딪힘" 줄로 어떤 물체가 길을 막는지 알 수 있음. 게임 동작에는 영향 없음.
    /// </summary>
    public sealed class PlayerBumpLogger : MonoBehaviour
    {
        private Collider last;
        private float lastTime = -10f;

        private void OnControllerColliderHit(ControllerColliderHit hit)
        {
            if (hit.collider == null || hit.normal.y > 0.7f) return;   // 바닥은 제외
            if (hit.collider == last && Time.time - lastTime < 2f) return;
            last = hit.collider;
            lastTime = Time.time;
            Transform t = hit.collider.transform;
            string path = t.name;
            for (Transform p = t.parent; p != null && path.Length < 120; p = p.parent) path = p.name + "/" + path;
            Debug.Log($"[걸림] '{path}' 에 부딪힘 ({hit.collider.GetType().Name}, 위치 {hit.point}, 높이 {hit.point.y - transform.position.y:F2})");
        }
    }
}
