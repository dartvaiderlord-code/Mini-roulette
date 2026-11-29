using System;
using System.Collections.Generic;
using UnityEngine;
using static Carousel.Shapes;

namespace Carousel
{
    public sealed partial class Stage : MonoBehaviour
    {
        public const float TableRadius = 1.54f, TableHeight = 1.025f;
        const int Cream = 0xFFF0C6, Teal = 0x458D8C, Red = 0xCB5546, Yellow = 0xEFC25F;
        public Camera Eye { get; private set; }
        public float Pulse { get; private set; }
        public float Flash { get; private set; }
        readonly Transform[] balloonStands = new Transform[4];

        public const int LampTarget = -12;
        public bool Blackout { get; private set; }
        readonly List<AimSurface.Instance> lampParts = new List<AimSurface.Instance>();
        readonly Vector3 lampMount = V(0, 5.99f, 0);
        int litLayers;
        public bool Blind, Night, Sick;
        float flashUntil;
        public const int BombTarget = -13;
        static readonly Vector3 BombBase = V(0,1.09f,0);
        Transform bomb;
        public bool Hidden => Blind || Blackout && !Night && Time.time >= flashUntil;

        void BuildTimer()
        {
            bomb = Group(transform, "Таймер", BombBase);
            Box(bomb,V(0,.074f,0),V(.55f,.148f,.39f),0x5C4940);
            Box(bomb,V(0,.16f,0),V(.50f,.055f,.35f),0x303F44);
            Box(bomb,V(0,.195f,.08f),V(.34f,.024f,.074f),0xEFAB44);
            for (int i=0;i<6;i++)
                Box(bomb,V((i%3-1)*.085f,.198f,-.02f-i/3*.065f),V(.058f,.018f,.045f),Cream);
            bomb.gameObject.SetActive(false);
        }


        public void SetBlackout(bool dark)
        {
            Blackout = dark;
            Eye.cullingMask = Hidden ? 0 : litLayers;
            Eye.backgroundColor = Ink(dark ? 0x000000 : 0xF8D8A2);
        }

        public bool Mild;
        readonly Dictionary<int, Fighter> cast = new Dictionary<int, Fighter>();
        Transform prop, rotor, flash;
        Light flashLamp;
        float recoil;
        Burst burst;
        AudioSource speaker, liquid;
        public void PurchaseSound() => speaker.PlayOneShot(purchase,.85f);
        public void VictorySound() => speaker.PlayOneShot(victory,.9f);
        AudioClip helmetHit, purchase, victory;
        AudioClip pop, click, whirr, fracture, spill, scatter;
        float spillAt = -1, scatterAt;
        int active, focus, propTarget, propActor;
        bool propBody;
        Impact queued;
        float resolveAt;
        Vector3 cameraBase, gaze, lastDirection;
        float shake, step, spinUntil;
        public void Setup()
        {
            var cam = Group(transform, "Камера", Vector3.zero);
            Eye = cam.gameObject.AddComponent<Camera>();
            Eye.depth = 10;
            litLayers = Eye.cullingMask;
            Eye.fieldOfView = 41;
            Eye.nearClipPlane = .08f;
            Eye.farClipPlane = 60;
            Eye.clearFlags = CameraClearFlags.SolidColor;
            Eye.backgroundColor = Ink(0xF8D8A2);
            cam.gameObject.AddComponent<AudioListener>();
            speaker = cam.gameObject.AddComponent<AudioSource>();
            speaker.spatialBlend = 0;
            liquid = Group(cam, "Жидкость", Vector3.zero).gameObject.AddComponent<AudioSource>();

            helmetHit = Sound("HelmetHit");
            purchase = Sound("Purchase");
            victory = Sound("LoafVictory");
            pop = Sound("Report");
            click = Sound("Click");
            whirr = Sound("Ratchet");
            fracture = Sound("Fracture");
            spill = Sound("Spill");
            scatter = Sound("Scatter");

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = Ink(0xEBDBC2);
            RenderSettings.ambientEquatorColor = Ink(0xC6B599);
            RenderSettings.ambientGroundColor = Ink(0x9D9792);
            var light = Group(transform, "Дневной свет", V(-4, 6, -3));
            light.rotation = Quaternion.Euler(48, -29, 0);
            var sun = light.gameObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = Ink(0xFFF1D2);
            sun.intensity = 1.07f;
            sun.shadows = LightShadows.Soft;
            Room();
            BuildTimer();
            var fixture = ModelLibrary.Load("Chandelier");
            var mount = Group(transform, "Люстра", lampMount);
            fixture.CollectSurfaces(fixture.Attach("fixture", mount), lampParts);
            var toys = ModelLibrary.Load("Playroom");
            toys.Attach("toys", transform);
            for (int i = 0; i < balloonStands.Length; i++)
            {
                var stand = Group(transform, "Воздушные шары", V(i % 2 == 0 ? -4.4f : 4.4f, .015f, i < 2 ? 2.3f : -4.1f));
                toys.Attach("balloons", stand);
                balloonStands[i] = stand;
            }
            BuildSpeaker();
            ToyTable();
            prop = MakeProp();
            flash = Ball(prop, V(0, .067f, .39f), V(.13f, .13f, .24f), Yellow);
            flashLamp = flash.gameObject.AddComponent<Light>();
            flashLamp.type = LightType.Point;
            flashLamp.color = Ink(0xFFC16A);
            flashLamp.range = 16f;
            flash.gameObject.SetActive(false);
            burst = new Burst(transform);
            cameraBase = V(.25f, 4.75f, -7.5f);
            gaze = V(0, 1.07f, .06f);
            cam.position = cameraBase;
            cam.LookAt(gaze);
        }

        static AudioClip Sound(string name)
        {
#if CAROUSEL_PORTABLE
            return AudioClip.FromFile(name);
#else
            return Resources.Load<AudioClip>("Audio/" + name);
#endif
        }

        void Wall(Vector3 at, Vector3 size, int color)
        {
            var wall = Box(transform, at, size, color);
            wall.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        void Room()
        {
            Box(transform, V(0, -.16f, 0), V(22, .3f, 22), 0xE8CD99);
            const float tileSize = 1.5f, edge = .005f;
            for (int x = -5; x <= 5; x++)
                for (int z = -6; z <= 3; z++)
                {
                    float left = Mathf.Max(-6.90f, (x - .5f) * tileSize + edge);
                    float right = Mathf.Min(6.90f, (x + .5f) * tileSize - edge);
                    float near = Mathf.Max(-8.30f, (z - .5f) * tileSize + edge);
                    float far = Mathf.Min(5.30f, (z + .5f) * tileSize - edge);
                    if (left >= right || near >= far) continue;
                    int color = (x + z) % 2 == 0 ? 0xE4BD8B : 0xE8CD99;
                    Box(transform, V((left + right) / 2, -.005f, (near + far) / 2),
                        V(right - left, .011f, far - near), color);
                }
            Wall(V(0, 3.3f, 5.4f), V(22, 6.6f, .2f), 0xF0D9A7);
            Wall(V(0, 1.0f, 5.24f), V(22, 2, .14f), 0x6A9F9A);
            Wall(V(0, 2.02f, 5.19f), V(13.85f, .105f, .27f), Cream);
            for (int i = -12; i <= 12; i++)
                Box(transform, V(i * .7f, .98f, 5.13f), V(.028f, 1.94f, .05f), 0x578C88);
            for (int s = -1; s <= 1; s += 2)
            {
                Wall(V(s * 7, 3, -1.5f), V(.2f, 6, 13.8f), 0xF3DEAD);
                Wall(V(s * 7, 1, -1.5f), V(.24f, 2, 13.8f), 0x75A4A0);
                Wall(V(s * 6.86f, 2.02f, -1.52f), V(.13f, .105f, 13.15f), Cream);
                for (int j = -3; j <= 2; j++)
                {
                    float z = j * 2 + .4f;
                    var plaque = Box(transform, V(s * 6.84f, 3.25f, z), V(.11f, .86f, .86f), Fighter.Colors[(j + 4) % 5]);
                    plaque.Rotate(j % 2 == 0 ? 45 : 0, 0, 0);
                    Ball(transform, V(s * 6.76f, 3.25f, z), V(.09f, .41f, .41f), Cream);
                    for (int k = 0; k < 3; k++)
                        Ball(transform, V(s * 6.79f, 1.13f + .18f * (k % 2), z + k * .22f), V(.08f, .115f, .115f), 0xD3CE9C);
                }

                for (int j = 0; j < 3; j++)
                {
                    float x = s * (3.65f + j * .41f);
                    var block = Box(transform, V(x, .37f + (j == 1 ? .64f : 0), 3.12f), V(.68f, .7f, .68f), Fighter.Colors[(j + (s + 1)) % 5]);
                    block.Rotate(0, j * 14, 0);
                    Text(block, ((char)('А' + j)).ToString(), V(0, 0, -.51f), .12f, Cream);
                }
            }

            var ceiling = Box(transform, V(0, 6.09f, -1.5f), V(14.25f, .2f, 13.98f), 0xF4E5BD);
            ceiling.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Wall(V(0, 3, -8.4f), V(14, 6, .18f), 0xEBCFA0);
            Wall(V(0, 1, -8.26f), V(14, 2, .14f), 0x79A9A2);
            Wall(V(0, 2.02f, -8.22f), V(13.85f, .105f, .25f), Cream);
            for (int j = -4; j <= 4; j++)
            {
                var tile = Box(transform, V(j * 1.36f, 2.85f, -8.23f), V(.54f, .54f, .08f), Fighter.Colors[(j + 5) % 5]);
                tile.Rotate(0, 0, 45);
            }

            // Painted wooden sun, pennants and a framed club sign on the back wall.
            var sun = Group(transform, "Солнце", V(-4.35f, 3.35f, 5.02f));
            Ball(sun, Vector3.zero, V(1.25f, 1.25f, .11f), Yellow);
            for (int i = 0; i < 12; i++)
            {
                float a = i * Mathf.PI / 6;
                var ray = Box(sun, V(Mathf.Sin(a) * .86f, Mathf.Cos(a) * .86f, 0), V(.14f, .29f, .09f), Yellow);
                ray.localRotation = Quaternion.Euler(0, 0, -i * 30);
            }

            Box(transform, V(0, 3.25f, 5.02f), V(4.65f, 1.17f, .13f), 0xA8805F);
            Box(transform, V(0, 3.28f, 4.93f), V(4.53f, 1.06f, .1f), Teal);
            Text(transform, "К А Р У С Е Л Ь", V(0, 3.33f, 4.85f), .094f, Cream);
            for (int j = 0; j < 19; j++)
            {
                float x = -6.3f + j * .7f, y = 4.33f + .015f * x * x;
                Rod(transform, V(x, y, 4.8f), V(x + .7f, 4.33f + .015f * (x + .7f) * (x + .7f), 4.8f), .014f, 0x796B57);
                var flag = Box(transform, V(x + .25f, y - .14f, 4.79f), V(.25f, .25f, .042f), Fighter.Colors[j % 5]);
                flag.Rotate(0, 0, 45);
            }
        }

        void ToyTable()
        {
            Disc(transform, V(0, .028f, 0), 2.23f, .045f, Teal);
            Disc(transform, V(0, .055f, 0), 2.04f, .02f, 0x87AF9F);
            for (int s = -1; s <= 1; s += 2)
                for (int k = -1; k <= 1; k += 2)
                    Rod(transform, V(s * .94f, .05f, k * .94f), V(s * .75f, .94f, k * .75f), .105f, Yellow);
            Disc(transform, V(0, .91f, 0), TableRadius, .18f, Red);
            Disc(transform, V(0, 1.005f, 0), TableRadius, .04f, 0xF0C76F);
            Disc(transform, V(0, 1.029f, 0), .91f, .011f, 0xEAB862);
            for (int i = 0; i < 42; i++)
            {
                float a = i * Mathf.PI / 21;
                var mark = Box(transform, V(Mathf.Sin(a) * 1.36f, 1.029f, Mathf.Cos(a) * 1.36f), V(.032f, .008f, i % 7 == 0 ? .14f : .075f), Cream);
                mark.Rotate(0, i * 360f / 42, 0);
            }

            Disc(transform, V(0, 1.05f, 0), .34f, .035f, Teal);
            Disc(transform, V(0, 1.073f, 0), .235f, .018f, Cream);
        }

        void ClearEffects()
        {
            burst?.Clear();
            if (liquid) liquid.Stop();
            if (speaker) speaker.Stop();
            scatterAt = 0;
        }

        public void ReleaseCast()
        {
            ClearEffects();
            foreach (var f in cast.Values) f.Release();
            cast.Clear();
        }

        public void Reseat(Seat[] seats)
        {
            ViewAs(0);
            gloveOwner = null;
            ReleaseCast();
            focus = 0;
            active = 0;
            propTarget = 0;
            queued = null;
            flashUntil = 0;
            bomb.gameObject.SetActive(false);
            step = spinUntil = Pulse = Flash = shake = recoil = 0;
            spillAt = -1;
            for (int i = 0; i < seats.Length; i++)
            {
                float a = (i + .5f) * (2f * Mathf.PI / seats.Length);
                var f = new Fighter(transform, V(Mathf.Sin(a) * 2.05f, .03f, Mathf.Cos(a) * 2.05f), i);
                cast.Add(seats[i].id, f);
                if (!seats[i].alive)
                    f.Drop(false, null, burst);
            }
        }

        public void Show(TableState state, bool play)
        {
            bomb.gameObject.SetActive(state.bombEnd > 0);
            foreach (var seat in state.players)
                if (cast.TryGetValue(seat.id, out var seated)) { seated.LeanDirection = seat.lean; seated.SetHelmet(seat.helmet && seat.alive); }
            active = state.turn;
            var shot = state.shot;
            if (play && shot != null)
            {
                ResolveImpact();
                queued = shot;
                propActor = shot.actor;
                propTarget = shot.target;
                propBody = shot.body;
                lastDirection = shot.direction?.Length == 3 ? V(shot.direction[0], shot.direction[1], shot.direction[2]) : Vector3.zero;
                resolveAt = Time.time + (shot.spin ? .38f : .18f);
                step = resolveAt + .34f;
                if (shot.spin)
                {
                    spinUntil = resolveAt;
                    speaker.PlayOneShot(whirr, .55f);
                }
            }

            if (!(queued != null && queued.effect == "lamp"))
                SetBlackout(state.lightsOut);

            foreach (var p in state.players)
                if (!p.alive && !(queued != null && (queued.effect == "timeout" || queued.effect == "explosion" ||
                    queued.target == p.id && (queued.hit || queued.effect == "book"))) && cast.TryGetValue(p.id, out var f))
                    f.Drop(false, null, burst);
        }

        void ResolveImpact()
        {
            if (queued == null)
                return;
            var shot = queued;
            queued = null;
            if (shot.effect == "timeout" || shot.effect == "explosion")
            {
                speaker.PlayOneShot(pop,1);
                speaker.PlayOneShot(scatter,.8f);
                var random = new System.Random(shot.seed);
                foreach (var person in cast.Values)
                    if (!person.Fallen) person.Drop(true, random, burst);
                shake = Pulse = 1;
                if (shot.hit) flashUntil = Time.time + .1f;
                return;
            }
            if (shot.effect == "book")
            {
                if (cast.TryGetValue(shot.target,out var victim))
                    victim.Drop(true,new System.Random(shot.seed),burst);
                speaker.PlayOneShot(fracture,.55f);
                return;
            }
            if (shot.effect == "lamp") SetBlackout(true);
            speaker.PlayOneShot(shot.hit ? pop : click, shot.hit ? .8f : .6f);
            if (shot.hit) { recoil = 1; Flash = 1; flashUntil = Time.time + .1f; }
            if (shot.hit && shot.effect == "helmet") speaker.PlayOneShot(helmetHit,.77f);
            if (shot.hit && shot.target == SpeakerTarget) speaker.PlayOneShot(scatter, .56f);
            if ((shot.effect == "wound" || shot.effect == "bodyKill") && cast.TryGetValue(shot.target, out var wounded))
            {
                wounded.Splash(wounded.Torso.position + Vector3.up * .83f + wounded.Root.forward * .35f, true, new System.Random(shot.seed));
                speaker.PlayOneShot(fracture, .44f);
                Pulse = .6f;
                if (shot.effect == "bodyKill") wounded.Drop(true, new System.Random(shot.seed), burst, true);
            }
            if (shot.hit && shot.effect == "burst" && cast.TryGetValue(shot.target, out var target))
            {
                var spray = new System.Random(shot.seed ^ 0x16a7);
                foreach (var participant in cast.Values)
                    participant.Splash(target.Head.position, participant == target, spray);
                target.Drop(true, new System.Random(shot.seed), burst);
                speaker.PlayOneShot(fracture, .61f);
                spillAt = Time.time + .14f;
                recoil = 1;
                Flash = Pulse = 1;
                shake = 1;
            }
        }

        public void Watch(int id)
        {
            focus = id;
        }

        void Update()
        {
            if (!Eye)
                return;
            PoseSpeaker();
            if (spillAt >= 0 && Time.time >= spillAt)
            {
                liquid.PlayOneShot(spill, .62f);
                spillAt = -1;
            }

            if (queued != null && Time.time >= resolveAt)
                ResolveImpact();
            for (int i = 0; i < balloonStands.Length; i++)
                balloonStands[i].localRotation = Quaternion.Euler(Mathf.Sin(Time.time * .73f + i) * 1.4f, i * 67, Mathf.Cos(Time.time * .87f + i) * 1.7f);
            float dt = Mathf.Min(Time.deltaTime, .1f);
            recoil = Mathf.Max(0, recoil - dt * 4.8f);
            flash.gameObject.SetActive(Time.time < flashUntil);
            flashLamp.intensity = Mild ? 2 : 8;
            Eye.cullingMask = Hidden ? 0 : litLayers;
            var attention = cast.TryGetValue(active, out var actor) ? actor.Head.position : cameraBase;
            foreach (var f in cast)
                f.Value.Pose(f.Key == active, Time.time, f.Key == active ? Vector3.zero : attention);
            burst.Tick(dt);
            if (burst.Landed && Time.time >= scatterAt)
            {
                speaker.PlayOneShot(scatter, .46f);
                scatterAt = Time.time + .48f;
            }
            Flash = Mathf.Max(0, Flash - dt * 8);
            Pulse = Mathf.Max(0, Pulse - dt * .39f);
            shake = Mathf.Max(0, shake - dt * 1.04f);
            var origin = cameraBase;
            var look = gaze;
            if (focus != 0 && cast.TryGetValue(focus, out var subject))
            {
                look = Vector3.Lerp(look, subject.Torso.position + Vector3.up * .57f, .64f);
                origin += V(look.x * .36f, 0, .82f);
            }

            var wobble = V(Mathf.Sin(Time.time * 67), Mathf.Cos(Time.time * 73), 0) * shake * shake * (Mild ? 0 : .19f);
            if (viewSeat == 0)
            {
                Eye.fieldOfView = 41;
                Eye.transform.position = Vector3.Lerp(Eye.transform.position, origin, dt * 6);
                Eye.transform.rotation = Quaternion.Slerp(Eye.transform.rotation, Quaternion.LookRotation(look - Eye.transform.position), dt * 8);
                Eye.transform.position += wobble;
            }
            else
            {
                Look(0, 0);
                Eye.transform.position += wobble * .69f;
            }

            if (spinUntil > Time.time)
                rotor.Rotate(0, 0, dt * 1000);
            Vector3 pos = V(0, 1.27f, 0), dir = V(.7f, .04f, .25f);
            if (cast.TryGetValue(Time.time < step ? propActor : active, out var holder))
            {
                pos = holder.Hand.position;
                dir = -holder.Root.position;
                dir.y = 0;
            }

            if (Time.time < step && propTarget == 0 && lastDirection.sqrMagnitude > .01f)
                dir = lastDirection;
            if (Time.time < step && cast.TryGetValue(propTarget, out var target))
                dir = (propBody ? target.Torso.position + Vector3.up * .8f : target.Head.position) - pos;
            if (Time.time < step && propTarget == BombTarget) dir = BombBase - pos;
            if (Time.time < step && propTarget == LampTarget) dir = lampMount - Vector3.up - pos;
            if (Time.time < step && propTarget == SpeakerTarget) dir = cabinet.position + Vector3.up * 1.35f - pos;
            PositionProp(pos, dir, holder);
        }
    }
}
