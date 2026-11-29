using System;
using System.Collections.Generic;
using UnityEngine;
using static Carousel.Shapes;

namespace Carousel
{
    public sealed partial class Stage
    {
        Transform glove, cuff, wrist, viewRig;
        Fighter gloveOwner;
        int viewSeat;
        float yaw, pitch, selfBlend;
        public bool AimingAtSelf { get; set; }
        public int FieldOfView = 72;
        public bool Turning => Time.time < spinUntil;
        public bool Acting => Time.time < step;

        public void ViewAs(int id)
        {
            if (viewSeat == id)
                return;
            if (cast.TryGetValue(viewSeat, out var old))
                old.Root.gameObject.SetActive(true);
            viewSeat = id;
            selfBlend = 0;
            if (!cast.TryGetValue(id, out var player))
                return;
            player.Root.gameObject.SetActive(false);
            Vector3 heading = player.Root.forward;
            float farthest = 0;
            foreach (var entry in cast)
            {
                if (entry.Key == id || entry.Value.Fallen) continue;
                var toSeat = entry.Value.Head.position - player.Head.position;
                if (toSeat.sqrMagnitude > farthest)
                {
                    farthest = toSeat.sqrMagnitude;
                    heading = toSeat;
                }
            }
            yaw = (float)(Math.Atan2(heading.x, heading.z) * 180 / Math.PI);
            pitch = 4;
            Look(0, 0);
        }

        public void Look(float horizontal, float vertical)
        {
            if (!cast.TryGetValue(viewSeat, out var player))
                return;
            yaw = (yaw + horizontal) % 360;
            pitch = Math.Max(-76, Math.Min(76, pitch + vertical));
            Eye.transform.position = player.Head.position + Vector3.up * .045f;
            Eye.transform.rotation = Quaternion.Euler(pitch + (Sick ? 15f * Mathf.Sin(Time.time * 2.2f) : 0), yaw + (Sick ? 22 * Mathf.Sin(Time.time * 1.65f) : 0), player.Roll + (Sick ? 10 * Mathf.Sin(Time.time * 2.55f) : 0));
            Eye.fieldOfView = FieldOfView;
        }

        public bool AimedBody { get; private set; }
        public int AimedSeat()
        {
            Vector3 ray = Eye.transform.forward, eye = Eye.transform.position;
            int target = 0;
            AimedBody = false;
            float nearest = float.PositiveInfinity;
            if (ray.y < -.00001f)
            {
                float t = (TableHeight - eye.y) / ray.y;
                Vector3 top = eye + ray * t;
                if (t > 0 && top.x*top.x + top.z*top.z <= TableRadius*TableRadius) nearest = t;
            }
            foreach (var entry in cast)
            {
                if (entry.Key == viewSeat || entry.Value.Fallen) continue;
                float hit = entry.Value.AimDistance(eye, ray, nearest, out bool body);
                if (hit < nearest)
                {
                    nearest = hit;
                    target = entry.Key;
                    AimedBody = body;
                }
            }
            if (bomb.gameObject.activeSelf)
            {
                float hit = AimSurface.BoxDistance(eye, ray, BombBase - V(.28f,0,.20f), BombBase + V(.28f,.23f,.20f));
                if (hit < nearest) { nearest = hit; target = BombTarget; }
            }
            float speakerHit = SpeakerDistance(eye, ray);
            if (speakerHit < nearest) { nearest = speakerHit; target = SpeakerTarget; }
            if (!Blackout)
                foreach (var part in lampParts)
                {
                    Vector3 start = part.Node.InverseTransformPoint(eye);
                    Vector3 direction = part.Node.InverseTransformPoint(eye + ray) - start;
                    if (part.Surface.Distance(start, direction, nearest) < nearest) return LampTarget;
                }
            return target;
        }

        public void Twirl()
        {
            spinUntil = Time.time + .56f;
            speaker.PlayOneShot(whirr, .55f);
        }

        void PositionProp(Vector3 rest, Vector3 direction, Fighter holder)
        {
            bool holding = viewSeat != 0 && (Time.time < step ? propActor : active) == viewSeat;
            Transform anchor = holding ? viewRig : transform;
            if (prop.parent != anchor)
            {
                prop.SetParent(anchor, true);
                prop.localScale = V(1, 1, 1);
            }
            if (holder != gloveOwner)
            {
                gloveOwner?.HoldProp(false);
                gloveOwner = holder;
                if (holder != null)
                {
                    var model = ModelLibrary.Load("Revolver");
                    model.Repaint("hand", glove, holder.Palette);
                    model.Repaint("cuff", cuff, holder.Palette);
                }
            }
            cuff.gameObject.SetActive(holding);
            if (holding)
            {
                glove.gameObject.SetActive(true);
                float phase = Math.Max(0, (spinUntil - Time.time) / .56f);
                float tilt = Mathf.Sin(Mathf.PI * phase);
                // Anchor the display pose in screen space across the supported vertical FOV range.
                float framing = (float)(Math.Tan(Eye.fieldOfView * Math.PI / 360) / Math.Tan(72 * Math.PI / 360));
                bool self = Acting ? propActor == propTarget : AimingAtSelf;
                float travel = Time.deltaTime / .32f;
                selfBlend = self ? Mathf.Min(1, selfBlend + travel) : Mathf.Max(0, selfBlend - travel);
                float blend = selfBlend * selfBlend * (3 - 2 * selfBlend);
                float dip = Mathf.Sin(blend * Mathf.PI);
                var restPose = V(.26f * framing, -.145f * framing + .035f * tilt, .71f - .045f * recoil);
                // The sleeve extends through the bottom of the frame throughout the turn.
                var selfPose = V(.055f, -.43f, .82f);
                float scale = Mathf.Lerp(1, framing, blend);
                viewRig.localScale = V(scale, scale, 1);
                prop.localPosition = Vector3.Lerp(restPose, selfPose, blend) - Vector3.up * (.26f * framing * dip);
                prop.localRotation = Quaternion.Euler(Mathf.Lerp(-4 - 9 * tilt, -33, blend) - 13 * recoil,
                    -26 - 149 * blend, Mathf.Lerp(-8 - 22 * tilt, -11, blend));
                return;
            }

            selfBlend = 0;
            if (direction.sqrMagnitude > .001f)
                prop.rotation = Quaternion.Slerp(prop.rotation, Quaternion.LookRotation(direction), Time.deltaTime * 12);
            Vector3 target = holder == null ? rest : rest - (wrist.position - prop.position);
            prop.position = Vector3.Lerp(prop.position, target - prop.forward * (.08f * recoil), Mathf.Min(1, Time.deltaTime * 13));
            bool inHand = holder != null && (wrist.position - rest).sqrMagnitude < .012f;
            glove.gameObject.SetActive(inHand);
            holder?.HoldProp(inHand);
        }

        Transform MakeProp()
        {
            viewRig = Group(Eye.transform, "Вид от первого лица", Vector3.zero);
            var root = Group(transform, "Револьвер", V(0, 1.34f, 0));
            var model = ModelLibrary.Load("Revolver");
            model.Attach("frame", root);
            var axis = V(0, .036f, 0);
            rotor = Group(root, "Барабан", axis);
            model.Attach("cylinder", rotor).localPosition -= axis;
            wrist = Group(root, "Запястье", V(.062f, -.193f, -.175f));
            glove = model.Attach("hand", root);
            cuff = model.Attach("cuff", root);
            cuff.gameObject.SetActive(false);
            glove.gameObject.SetActive(false);
            return root;
        }
    }
}
