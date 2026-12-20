using SE.Runtime.Rendering;
using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// airhimars (2026-12-20, user: "the himars missiles should be smaller, launch fairly slow and launch in the direction
    /// that the tubes are facing"): the missile battery's rocket.
    /// - Launch: it leaves its tube along the pod's axis (the bootstrap passes the tube mouth and the axis from
    ///   UnitRenderer.TryLauncherTube) at a modest speed and accelerates away; only once clear of the pod does it curve over
    ///   toward the target and dive onto it. The path is a cubic Bezier whose first leg lies along the tube axis, flown with
    ///   a progress that starts at ~15% of the mean speed and ends near twice it (HimarsPosition), arriving exactly at the
    ///   server's impact time.
    /// - Size: a slim rocket that fits its tube (~a fifth of the truck's length), with a small motor flame and a thin trail.
    /// - Light: a local flash at the tube mouth and a backblast glow behind the pod with a short falloff (HimarsLaunch); the
    ///   battery-round launch used to light a 2.5-unit circle of ground and trees bright yellow.
    /// - Ripple: an Extra Salvo's rockets leave the pod the server's ripple apart (launch event 'dl', Flight.Age starts negative).
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        /// <summary>Rocket body scale (MeshKit.StrategicMissile, ~1.18 long): ~.07 long, the tube is ~.17.</summary>
        const float HimarsBody = .058f;
        /// <summary>Progress at the start relative to the mean (the rest is the quadratic acceleration).</summary>
        const float HimarsKick = .15f;

        /// <summary>Where a HIMARS rocket is at fraction t of its flight (map space).</summary>
        static float3 HimarsPosition(in Flight f, float t)
        {
            float s = HimarsKick * t + (1f - HimarsKick) * t * t;
            var flat = new float3(f.To.x - f.From.x, 0, f.To.z - f.From.z);
            float dist = math.length(flat);
            var h = dist > 1e-4f ? flat / dist : new float3(0, 0, 1);
            // the first leg along the tube; the last comes down onto the target from above and a little short of it
            float lead = math.max(.8f, dist * .5f);
            var p1 = f.From + f.Dir * lead;
            var p2 = f.To + Up * (.5f + dist * .6f) - h * (dist * .08f);
            float u = 1f - s;
            return u * u * u * f.From + 3f * u * u * s * p1 + 3f * u * s * s * p2 + s * s * s * f.To;
        }

        /// <summary>The axis a rocket leaves along when no pod was found: toward the target at 45 degrees.</summary>
        static float3 DefaultLaunchAxis(float3 from, float3 to)
        {
            var h = math.normalizesafe(new float3(to.x - from.x, 0, to.z - from.z), new float3(0, 0, 1));
            return math.normalize(h * .7071f + Up * .7071f);
        }

        void HimarsTravel(ref Flight f, float3 p, float3 heading, float moved)
        {
            missileBodies.Add(InstanceData.TRS(MapSpace.W(p), quaternion.LookRotationSafe(MapSpace.W(heading), Up), new float3(HimarsBody), new float4(.93f, .92f, .86f, 0)));
            var nozzle = p - heading * HimarsBody * .55f;
            // the motor: a short hot streak and a small glow
            Emit(nozzle, float3.zero, .012f, 0, .04f, new float3(1f, .96f, .82f), new float3(1f, .62f, .26f), 1f, true, 2.6f, 0, 0, Streak, -heading * .085f);
            Emit(nozzle, float3.zero, .026f, 0, .045f, new float3(1f, .80f, .48f), new float3(1f, .46f, .16f), .5f, true, 1.6f);
            // a thin white trail laid by distance travelled
            float spacing = .032f / math.max(.35f, Intensity);
            f.TrailDistance += moved;
            int n = 0;
            while (f.TrailDistance >= spacing && n < 5)
            {
                f.TrailDistance -= spacing; n++;
                var at = p - heading * (f.TrailDistance + HimarsBody * .6f);
                float g = R() * .05f;
                Emit(at, Wind * .05f + RandDir() * .008f, .016f, .07f, 3.2f + R() * 1.4f,
                    new float3(.90f + g, .90f + g, .88f + g), new float3(.68f, .70f, .71f), .5f, false, 0, .5f, .01f);
            }
            if (n == 5) f.TrailDistance = 0;
        }

        /// <summary>
        /// A rocket leaving its tube at <paramref name="from"/> along <paramref name="axis"/> (map space): a small flash at the
        /// mouth, the backblast out of the rear of the pod (a short-lived glow, smoke rolling back and down off the bed, a
        /// little dust) and a light with a short reach.
        /// </summary>
        public void HimarsLaunch(float3 from, float3 axis)
        {
            var rear = from - axis * .19f;   // the back of the pod (its tubes are ~.17 long)
            float ground = GroundAt != null ? GroundAt(rear.x, rear.z) : rear.y - .1f;
            FlashLight(from + axis * .02f, 1.5f, .42f, 0f, .1f);
            FlashLight(rear, 1.1f, .34f, 0f, .14f);
            Blast?.Invoke(from, .15f);
            // the mouth: a brief white-hot puff ahead of the rocket
            Emit(from, axis * .2f, .03f, .05f, .09f, new float3(1f, .96f, .84f), new float3(1f, .62f, .26f), .9f, true, 3f);
            // the backblast: a hot core behind the pod, then smoke blown back along the axis and spilling down over the bed
            Emit(rear, -axis * .25f, .035f, .08f, .12f, new float3(1f, .86f, .55f), new float3(1f, .45f, .15f), .8f, true, 2.4f);
            int n = (int)(7 * math.max(.4f, Intensity));
            for (int k = 0; k < n; k++)
            {
                var v = -axis * (.35f + R() * .35f) + RandDir() * .12f;
                float g = R() * .06f;
                Emit(rear + RandDir() * .01f, v, .03f, .12f, 1.6f + R() * 1.2f,
                    new float3(.80f + g, .78f + g, .74f + g), new float3(.66f, .65f, .63f), .45f, false, 0, 2.2f, .02f);
            }
            // where the blast reaches the ground behind the truck: a low skirt of dust
            var floor = new float3(rear.x - axis.x * .12f, ground + .02f, rear.z - axis.z * .12f);
            for (int k = 0; k < 3; k++)
            {
                float a = R() * 6.283f;
                Emit(floor, new float3(math.cos(a), .02f, math.sin(a)) * (.18f + R() * .12f), .03f, .11f, 1.2f + R() * .6f,
                    new float3(.55f, .48f, .38f), new float3(.62f, .58f, .52f), .28f, false, 0, 2f, .004f);
            }
            for (int k = 0; k < 3; k++)
            {
                var v = (-axis * .5f + RandDir() * .35f) * (.6f + R() * .5f);
                Emit(rear, v, .004f, 0, .2f + R() * .2f, new float3(1f, .85f, .5f), new float3(1f, .4f, .1f), 1f, true, 2f, .8f, -1.5f, Streak, default, true);
            }
        }
    }
}
