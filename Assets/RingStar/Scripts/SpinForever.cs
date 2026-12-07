using UnityEngine;

namespace RingStar
{
    /// <summary>Constant rotation around the sprite pivot. CSS rotate(360deg) in 40 s is clockwise on screen = -9 deg/s in Unity.</summary>
    public class SpinForever : MonoBehaviour
    {
        public float degreesPerSecond = -9f;

        void Update()
        {
            transform.localRotation = Quaternion.Euler(0f, 0f, degreesPerSecond * DesignSpace.Now);
        }
    }
}
