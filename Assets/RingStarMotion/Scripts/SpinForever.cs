using UnityEngine;

namespace RingStarMotion
{
    /// <summary>Constant rotation around the sprite pivot. CSS rotate(360deg) in 40 s is clockwise on screen = -9 deg/s in Unity.</summary>
    public class SpinForever : MonoBehaviour
    {
        public float degreesPerSecond = -9f;

        internal void Sample(float now)
        {
            transform.localRotation = Quaternion.Euler(0f, 0f, degreesPerSecond * now);
        }
    }
}
