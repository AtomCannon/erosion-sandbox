using UnityEngine;
using UnityEngine.InputSystem;

namespace Terrarium
{
    /// <summary>
    /// Isometric orbit camera. Right drag rotates, middle drag or WASD pans, the wheel zooms toward the
    /// cursor, Q and E turn. Orthographic by default for the diorama look; P toggles perspective.
    ///
    /// Every input moves a goal (where the view wants to be) and the view itself glides after it with
    /// exponential damping, so nothing ever jumps: a wheel notch eases in, a drag lets go with a little
    /// drift, a flight to a settlement leaves and arrives softly. The damping is frame-rate independent.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public sealed class OrbitCamera : MonoBehaviour
    {
        public TerrariumSim sim;
        /// <summary>Where the view is now (read these); the goals below are where it is heading.</summary>
        public Vector3 target;
        public float yaw = 35f, pitch = 34f, zoom = 300f;
        public Vector3 targetGoal;
        public float yawGoal = 35f, pitchGoal = 34f, zoomGoal = 300f;
        public bool orthographic = true;
        [Header("Feel")]
        [Tooltip("Seconds for the view to cover most of the way to where it is heading (pan, turn).")]
        [Range(0.01f, 0.5f)] public float glide = 0.09f;
        [Tooltip("The same for zooming.")]
        [Range(0.01f, 0.5f)] public float zoomGlide = 0.12f;
        [Tooltip("How long a drag keeps drifting after the button is let go (s).")]
        [Range(0f, 1f)] public float drift = 0.22f;
        [HideInInspector] public bool blockMouse;   // set by the UI while the pointer is over a panel
        [HideInInspector] public bool topDown;      // the strategic map: straight down, flat, like a chart on a table
        bool wasTopDown; float pitchBefore, yawBefore; bool orthoBefore;

        Camera cam;
        Vector2 lastMouse;
        Vector3 panVel; float yawVel;               // drift after a drag, in goal units per second
        bool dragging; bool started;

        void Awake() { cam = GetComponent<Camera>(); }

        void OnEnable()
        {
            if (sim) sim.Generated += Frame;
        }
        void OnDisable() { if (sim) sim.Generated -= Frame; }

        public void Frame()
        {
            if (!sim) return;
            zoom = zoomGoal = sim.N * .6f;
            target = targetGoal = new Vector3(sim.N * .05f, sim.seaLevel * TerrariumSim.VEX, -sim.N * .07f);
            flyT = -1; panVel = Vector3.zero; yawVel = 0;
        }

        /// <summary>Jump straight to a view (no glide), e.g. after loading a save.</summary>
        public void Snap()
        {
            target = targetGoal; yaw = yawGoal; pitch = pitchGoal; zoom = zoomGoal;
        }

        /// <summary>Turn and tilt the view, gliding there.</summary>
        public void Look(float toYaw, float toPitch) { yawGoal = toYaw; pitchGoal = Mathf.Clamp(toPitch, 12f, 90f); }

        // a smooth flight to somewhere the user picked (a notice, a settlement card)
        Vector3 flyFrom, flyTo; float flyZoomFrom, flyZoomTo, flyT = -1, flyLen = 1.2f;
        public void FlyTo(Vector2 cell, float toZoom = 45f)
        {
            if (!sim) return;
            float h = sim.SurfaceAt(cell.x, cell.y) * TerrariumSim.VEX;
            flyFrom = targetGoal; flyTo = new Vector3(cell.x - sim.N * .5f, h, cell.y - sim.N * .5f);
            flyZoomFrom = zoomGoal; flyZoomTo = toZoom; flyT = 0;
            // longer hops take a little longer, but never drag
            flyLen = Mathf.Lerp(1.0f, 1.8f, Mathf.Clamp01(Vector3.Distance(flyFrom, flyTo) / (sim.N * .6f)));
            panVel = Vector3.zero; yawVel = 0;
        }

        static float Damp(float dt, float tau) => 1f - Mathf.Exp(-dt / Mathf.Max(1e-4f, tau));
        static float EaseInOut(float t) => t < .5f ? 4 * t * t * t : 1 - Mathf.Pow(-2 * t + 2, 3) / 2;

        void LateUpdate()
        {
            var m = Mouse.current; var k = Keyboard.current;
            float dt = Mathf.Min(Time.unscaledDeltaTime, .1f);
            float N = sim ? sim.N : 512;
            if (!started) { targetGoal = target; yawGoal = yaw; pitchGoal = pitch; zoomGoal = zoom; started = true; }

            if (flyT >= 0)
            {
                flyT = Mathf.Min(1, flyT + dt / flyLen);
                float e = EaseInOut(flyT);
                targetGoal = Vector3.Lerp(flyFrom, flyTo, e);
                // rise a little to see the way on a long hop, then settle in
                float lift = Mathf.Clamp01(Vector3.Distance(flyFrom, flyTo) / Mathf.Max(1, flyZoomFrom * 2));
                zoomGoal = Mathf.Exp(Mathf.Lerp(Mathf.Log(flyZoomFrom), Mathf.Log(flyZoomTo), e)) * (1 + .5f * Mathf.Sin(e * Mathf.PI) * lift);
                if (flyT >= 1) flyT = -1;
            }
            if (topDown != wasTopDown)
            {
                if (topDown) { pitchBefore = pitchGoal; yawBefore = yawGoal; orthoBefore = orthographic; orthographic = true; pitchGoal = 90f; yawGoal = Mathf.Round(yaw / 90f) * 90f; }   // square to the map's edges
                else { orthographic = orthoBefore; pitchGoal = pitchBefore; yawGoal = yawBefore; }
                wasTopDown = topDown;
            }

            bool dragNow = false; Vector2 d = Vector2.zero;
            if (m != null)
            {
                Vector2 pos = m.position.ReadValue(); d = pos - lastMouse; lastMouse = pos;
                if (!blockMouse)
                {
                    if (m.rightButton.isPressed)
                    {
                        float dy = d.x * .25f; yawGoal += dy; yawVel = Mathf.Lerp(yawVel, dy / Mathf.Max(dt, 1e-3f), .5f); dragNow = true;
                        if (!topDown) pitchGoal = Mathf.Clamp(pitchGoal - d.y * .2f, 12f, 88f);
                    }
                    if (m.middleButton.isPressed)
                    {
                        var before = targetGoal;
                        Pan(-d.x * zoom * 2 / Screen.height, -d.y * zoom * 2 / Screen.height);
                        panVel = Vector3.Lerp(panVel, (targetGoal - before) / Mathf.Max(dt, 1e-3f), .5f); dragNow = true;
                    }
                    float wheel = m.scroll.ReadValue().y;
                    if (Mathf.Abs(wheel) > .01f)
                    {
                        // each notch zooms by a tenth, toward whatever is under the cursor
                        float notches = Mathf.Clamp(Mathf.Abs(wheel) >= 60 ? wheel / 120f : Mathf.Sign(wheel), -3, 3);
                        float to = Mathf.Clamp(zoomGoal * Mathf.Pow(.88f, notches), 12f, N * 1.2f);
                        if (GroundUnder(pos, out var p))
                        {
                            float r = to / zoomGoal;
                            var off = targetGoal - p; off.y = 0;
                            targetGoal = new Vector3(p.x + off.x * r, targetGoal.y, p.z + off.z * r);
                        }
                        zoomGoal = to; flyT = -1;
                    }
                }
            }
            if (k != null)
            {
                float sp = zoomGoal * 1.2f * dt;
                bool keyPan = false;
                if (k.wKey.isPressed) { Pan(0, sp); keyPan = true; }
                if (k.sKey.isPressed) { Pan(0, -sp); keyPan = true; }
                if (k.aKey.isPressed) { Pan(-sp, 0); keyPan = true; }
                if (k.dKey.isPressed) { Pan(sp, 0); keyPan = true; }
                if (k.qKey.isPressed) yawGoal -= 60 * dt;
                if (k.eKey.isPressed) yawGoal += 60 * dt;
                if (k.pKey.wasPressedThisFrame && !topDown) orthographic = !orthographic;
                if (keyPan) { flyT = -1; panVel = Vector3.zero; }
            }
            // let go of a drag: the view drifts on and slows, as if it had a little weight
            if (!dragNow && drift > 0)
            {
                float decay = Mathf.Exp(-dt / drift);
                if (panVel.sqrMagnitude > 1e-4f) targetGoal += panVel * dt;
                if (Mathf.Abs(yawVel) > 1e-3f) yawGoal += yawVel * dt;
                panVel *= decay; yawVel *= decay;
            }
            else if (dragNow && d.sqrMagnitude < .01f)
            {
                // holding still while dragging: no drift on release
                panVel *= Mathf.Exp(-dt / .05f); yawVel *= Mathf.Exp(-dt / .05f);
            }
            dragging = dragNow;

            float lim = N * .55f;
            targetGoal.x = Mathf.Clamp(targetGoal.x, -lim, lim); targetGoal.z = Mathf.Clamp(targetGoal.z, -lim, lim);
            zoomGoal = Mathf.Clamp(zoomGoal, 12f, N * 1.2f);

            // glide toward the goals (zoom in log space, so zooming in and out feel alike)
            float kp = Damp(dt, glide), kz = Damp(dt, zoomGlide);
            target = Vector3.Lerp(target, targetGoal, kp);
            yaw = yaw + Mathf.DeltaAngle(yaw, yawGoal) * kp;
            pitch = Mathf.Lerp(pitch, pitchGoal, kp);
            zoom = Mathf.Exp(Mathf.Lerp(Mathf.Log(Mathf.Max(1e-3f, zoom)), Mathf.Log(Mathf.Max(1e-3f, zoomGoal)), kz));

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

        /// <summary>The point on the ground (the level of the view's centre) under a screen position.</summary>
        bool GroundUnder(Vector2 screen, out Vector3 p)
        {
            p = default;
            if (!cam) return false;
            var ray = cam.ScreenPointToRay(screen);
            var plane = new Plane(Vector3.up, new Vector3(0, target.y, 0));
            if (!plane.Raycast(ray, out float t)) return false;
            p = ray.GetPoint(t);
            return true;
        }

        void Pan(float dx, float dz)
        {
            var right = Quaternion.Euler(0, yaw, 0) * Vector3.right;
            var fwd = Quaternion.Euler(0, yaw, 0) * Vector3.forward;
            targetGoal += right * dx + fwd * dz;
            flyT = -1;
        }
    }
}
