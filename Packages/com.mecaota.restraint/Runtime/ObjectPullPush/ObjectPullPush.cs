using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon.Common;

public enum PullPushMode
{
    Pull,
    Push
}

namespace Mecaota.Restraint.ObjectPullPush
{

    public class ObjectPullPush : UdonSharpBehaviour
    {
        // SetTargetObjects() 経由でキャッシュされた Rigidbody 配列（Inspector 設定分は未キャッシュのため座標を直接移動）
        private Rigidbody[] cachedRigidbodies = null;

        [Header("閾値")]
        public float minDistance = 0.1f;
        [Header("引き寄せ/押し出し対象(複数可)")]
        public GameObject[] targetObjects; // 操作対象（Inspector 設定のみの場合は Rigidbody を使用せず座標を直接移動）
        [Header("引き寄せ/押し出しの強さ")]
        public float force = 5f;
        [Header("InteractでPush/Pull切替を有効にする")]
        public bool enableInteractToggle = true;
        [Header("モード (Pull/Push)")]
        public PullPushMode mode = PullPushMode.Pull;
        [Header("自動動作")]
        public bool autoUpdate = false;


        /// <summary>Pull / Push モードを設定</summary>
        public void SetPullMode(PullPushMode newMode)
        {
            mode = newMode;
        }

        // 対象への移動／力ベクトルを計算（minDistance 未満はゼロ）
        private Vector3 GetForceVector(GameObject obj)
        {
            if (obj == null) return Vector3.zero;
            float dist = Vector3.Distance(transform.position, obj.transform.position);
            if (dist < minDistance)
            {
                return Vector3.zero;
            }
            Vector3 dir = (transform.position - obj.transform.position).normalized;
            if (mode == PullPushMode.Push) dir = -dir;
            return dir * force;
        }

        // SetTargetObjects() 呼び出し時に Rigidbody をキャッシュ（Inspector 設定分はここを通らない）
        private void CacheRigidbodies()
        {
            if (targetObjects == null)
            {
                cachedRigidbodies = null;
                return;
            }
            cachedRigidbodies = new Rigidbody[targetObjects.Length];
            for (int i = 0; i < targetObjects.Length; i++)
            {
                if (targetObjects[i] != null)
                {
                    cachedRigidbodies[i] = targetObjects[i].GetComponent<Rigidbody>();
                }
                else
                {
                    cachedRigidbodies[i] = null;
                }
            }
        }

        /// <summary>対象オブジェクトを差し替え、Rigidbody キャッシュを再構築</summary>
        public void SetTargetObjects(GameObject[] objs)
        {
            targetObjects = objs;
            CacheRigidbodies();
        }

        void Update()
        {
            if (autoUpdate)
            {
                DoAction();
            }
        }

        // VRC_Pickup 連携: Interact でモード切替、Use 押下中は自動更新を有効化
        public override void Interact()
        {
            if (enableInteractToggle)
            {
                ToggleMode();
            }
        }

        public override void OnPickupUseDown()
        {
            autoUpdate = true;
        }

        public override void OnPickupUseUp()
        {
            autoUpdate = false;
        }

        private void ToggleMode()
        {
            mode = (mode == PullPushMode.Pull) ? PullPushMode.Push : PullPushMode.Pull;
        }

        /// <summary>全 targetObjects へ即時 Pull / Push を適用（キャッシュ済み Rigidbody があれば Impulse で力を加える）</summary>
        public void DoAction()
        {
            if (targetObjects == null) return;
            for (int i = 0; i < targetObjects.Length; i++)
            {
                GameObject obj = targetObjects[i];
                if (obj == null) continue;
                Vector3 forceVec = GetForceVector(obj);
                Rigidbody rb = (cachedRigidbodies != null && i < cachedRigidbodies.Length) ? cachedRigidbodies[i] : null;
                if (rb != null)
                {
                    rb.AddForce(forceVec * rb.mass, ForceMode.Impulse);
                }
                else
                {
                    obj.transform.position += forceVec * Time.deltaTime;
                }
            }
        }
    }
}
