using AMP.Data;
using AMP.Threading;
using System;
using System.Threading;
using UnityEngine;

namespace AMP.Network.Data.Sync {
    internal struct ReplicaSpawn {
        private const float Timeout = 15f;
        private const float RetryDelay = 5f;

        private int request;
        private float deadline;
        private float retryAt;

        internal bool InProgress => deadline > 0f;
        internal bool HasFailed => retryAt > 0f;

        internal bool IsDue(float now) => now >= (InProgress ? deadline : retryAt);
        internal bool IsCurrent(int attempt) => InProgress && request == attempt;

        internal int Begin(float now) {
            deadline = now + Timeout;
            return ++request;
        }

        internal bool Fail(float now) {
            bool firstFailure = !HasFailed;
            deadline = 0f;
            retryAt = now + RetryDelay;
            return firstFailure;
        }

        internal void Complete() {
            deadline = 0f;
            retryAt = 0f;
        }
    }

    public class NetworkData {

        public long dataTimestamp = 0;

        public static long GetDataTimestamp() {
            if(ModManager.clientInstance != null) {
                return ModManager.clientInstance.netclient.FixedTimestamp;
            }
            return DateTimeOffset.Now.ToUnixTimeMilliseconds();
        }

        public void RecalculateDataTimestamp() {
            dataTimestamp = GetDataTimestamp();
        }

        #region Queued position apply
        // Only one apply per object waits for the main thread, it uses the newest data
        private int positionApplyQueued = 0;
        private Action positionApplyAction;

        internal void QueuePositionApply() {
            if(Interlocked.Exchange(ref positionApplyQueued, 1) == 1) return;

            if(positionApplyAction == null) positionApplyAction = RunQueuedPositionApply;
            Dispatcher.Enqueue(positionApplyAction);
        }

        private void RunQueuedPositionApply() {
            // Reset first, so a packet coming in meanwhile gets queued again
            Interlocked.Exchange(ref positionApplyQueued, 0);
            ApplyQueuedPosition();
        }

        internal virtual void ApplyQueuedPosition() { }
        #endregion

        public static float GetCompensationFactor(long originalDataTimestamp) {
            // 0.001f because we are using Milliseconds
            float factor = 0.001f * (GetDataTimestamp() - originalDataTimestamp + Config.LATENCY_COMP_ADDITION);
            factor = Mathf.Min(factor, Config.MAX_LATENCY_COMP_FACTOR);
            return factor;
        }


        public static float Compensate(float value, float velocity, float compensationFactor) {
            return value + (velocity * compensationFactor);
        }

        public static Vector3 Compensate(Vector3 value, Vector3 velocity, float compensationFactor) {
            return value + (velocity * compensationFactor);
        }

        /// <param name="angularVelocity">World space angular velocity in rad/s (like Rigidbody.angularVelocity), not euler angles</param>
        public static Quaternion Compensate(Quaternion value, Vector3 angularVelocity, float compensationFactor) {
            float angle = angularVelocity.magnitude * compensationFactor * Mathf.Rad2Deg;
            if(angle < 0.01f) return value;

            // World space rotation, so it gets applied on the left
            return Quaternion.AngleAxis(angle, angularVelocity.normalized) * value;
        }

    }
}
