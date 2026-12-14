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
        [HideInInspector] public bool topDown;      // the strategic map: straight down, flat, like a chart on a table
        bool wasTopDown; float pitchBefore, pitchGoal = -1, yawBefore, yawGoal = -999; bool orthoBefore;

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

        // a smooth flight to somewhere the user picked (a notice, a settlement card)
        Vector3 flyFrom, flyTo; float flyZoomFrom, flyZoomTo, flyT = -1;
        public void FlyTo(Vector2 cell, float toZoom = 45f)
        {
            if (!sim) return;
            float h = sim.SurfaceAt(cell.x, cell.y) * TerrariumSim.VEX;
            flyFrom = target; flyTo = new Vector3(cell.x - sim.N * .5f, h, cell.y - sim.N * .5f);
            flyZoomFrom = zoom; flyZoomTo = toZoom; flyT = 0;
        }

        void LateUpdate()
        {
            var m = Mouse.current; var k = Keyboard.current;
            float dt = Time.unscaledDeltaTime;
            if (flyT >= 0)
            {
                flyT = Mathf.Min(1, flyT + dt / 1.2f);
                float e = Mathf.SmoothStep(0, 1, flyT);
                target = Vector3.Lerp(flyFrom, flyTo, e);
                // ease out to see the way, then in
                zoom = Mathf.Lerp(flyZoomFrom, flyZoomTo, e) * (1 + .6f * Mathf.Sin(e * Mathf.PI) * Mathf.Clamp01(Vector3.Distance(flyFrom, flyTo) / Mathf.Max(1, zoom * 2)));
                if (flyT >= 1) flyT = -1;
            }
            if (topDown != wasTopDown)
            {
                if (topDown) { pitchBefore = pitch; yawBefore = yaw; orthoBefore = orthographic; orthographic = true; pitchGoal = 90f; yawGoal = Mathf.Round(yaw / 90f) * 90f; }   // square to the map's edges
                else { orthographic = orthoBefore; pitchGoal = pitchBefore; yawGoal = yawBefore; }
                wasTopDown = topDown;
            }
            if (pitchGoal >= 0)
            {
                pitch = Mathf.MoveTowards(pitch, pitchGoal, dt * 120f);
                if (Mathf.Abs(pitch - pitchGoal) < .01f) pitchGoal = -1;
            }
            if (yawGoal > -900)
            {
                yaw = Mathf.MoveTowardsAngle(yaw, yawGoal, dt * 120f);
                if (Mathf.Abs(Mathf.DeltaAngle(yaw, yawGoal)) < .01f) { yaw = yawGoal; yawGoal = -999; }
            }
            float N = sim ? sim.N : 512;
            if (m != null)
            {
                Vector2 pos = m.position.ReadValue(), d = pos - lastMouse; lastMouse = pos;
                if (!blockMouse)
                {
                    if (m.rightButton.isPressed) { yaw += d.x * .25f; if (!topDown && pitchGoal < 0) pitch = Mathf.Clamp(pitch - d.y * .2f, 12f, 88f); }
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
                if (k.pKey.wasPressedThisFrame && !topDown) orthographic = !orthographic;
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
