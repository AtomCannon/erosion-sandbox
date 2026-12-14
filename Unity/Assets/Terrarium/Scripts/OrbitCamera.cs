using UnityEngine;
using UnityEngine.InputSystem;

namespace Terrarium
{
    /// <summary>
    /// Isometric orbit camera. Right drag rotates, middle drag or WASD pans, the wheel zooms,
    /// Q and E turn. Orthographic by default for the diorama look; P toggles perspective.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public sealed class OrbitCamera : MonoBehaviour
    {
        public TerrariumSim sim;
        public Vector3 target;
        public float yaw = 35f, pitch = 34f, zoom = 300f;
        public bool orthographic = true;
        [HideInInspector] public bool blockMouse;   // set by the UI while the pointer is over a panel

        Camera cam;
        Vector2 lastMouse;

        void Awake() { cam = GetComponent<Camera>(); }

        void OnEnable()
        {
            if (sim) sim.Generated += Frame;
        }
        void OnDisable() { if (sim) sim.Generated -= Frame; }

        public void Frame()
        {
            if (!sim) return;
            zoom = sim.N * .6f;
            target = new Vector3(sim.N * .05f, sim.seaLevel * TerrariumSim.VEX, -sim.N * .07f);
        }

        void LateUpdate()
        {
            var m = Mouse.current; var k = Keyboard.current;
            float dt = Time.unscaledDeltaTime;
            float N = sim ? sim.N : 512;
            if (m != null)
            {
                Vector2 pos = m.position.ReadValue(), d = pos - lastMouse; lastMouse = pos;
                if (!blockMouse)
                {
                    if (m.rightButton.isPressed) { yaw += d.x * .25f; pitch = Mathf.Clamp(pitch - d.y * .2f, 12f, 88f); }
                    if (m.middleButton.isPressed) Pan(-d.x * zoom * 2 / Screen.height, -d.y * zoom * 2 / Screen.height);
                    float wheel = m.scroll.ReadValue().y;
                    if (Mathf.Abs(wheel) > .01f) zoom = Mathf.Clamp(zoom * Mathf.Pow(.9f, Mathf.Sign(wheel)), 12f, N * 1.2f);
                }
            }
            if (k != null)
            {
                float sp = zoom * 1.2f * dt;
                if (k.wKey.isPressed) Pan(0, sp);
                if (k.sKey.isPressed) Pan(0, -sp);
                if (k.aKey.isPressed) Pan(-sp, 0);
                if (k.dKey.isPressed) Pan(sp, 0);
                if (k.qKey.isPressed) yaw -= 60 * dt;
                if (k.eKey.isPressed) yaw += 60 * dt;
                if (k.pKey.wasPressedThisFrame) orthographic = !orthographic;
            }
            float lim = N * .55f;
            target.x = Mathf.Clamp(target.x, -lim, lim); target.z = Mathf.Clamp(target.z, -lim, lim);

            var rot = Quaternion.Euler(pitch, yaw, 0);
            var fwd = rot * Vector3.forward;
            cam.orthographic = orthographic;
            if (orthographic)
            {
                float far = N * 2 + 600;
                transform.SetPositionAndRotation(target - fwd * far, rot);
                cam.orthographicSize = zoom;
                cam.nearClipPlane = 1; cam.farClipPlane = far * 2;
            }
            else
            {
                cam.fieldOfView = 35;
                float dist = zoom / Mathf.Tan(cam.fieldOfView * .5f * Mathf.Deg2Rad);
                transform.SetPositionAndRotation(target - fwd * dist, rot);
                cam.nearClipPlane = Mathf.Max(.5f, dist * .01f); cam.farClipPlane = dist + N * 3;
            }
        }

        void Pan(float dx, float dz)
        {
            var right = Quaternion.Euler(0, yaw, 0) * Vector3.right;
            var fwd = Quaternion.Euler(0, yaw, 0) * Vector3.forward;
            target += right * dx + fwd * dz;
        }
    }
}
