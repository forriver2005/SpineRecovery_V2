using UnityEngine;

namespace RingExercise
{
    /// <summary>Rotates clockwise at a constant speed (outer dotted ring).</summary>
    public class SpinForever : MonoBehaviour
    {
        public float secondsPerTurn = 40f;

        internal void Sample(float now)
        {
            float turns = Mathf.Repeat(now / secondsPerTurn, 1f);
            transform.localRotation = Quaternion.Euler(0f, 0f, -360f * turns);
        }
    }
}
