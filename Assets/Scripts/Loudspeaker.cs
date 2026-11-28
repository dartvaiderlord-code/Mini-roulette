using UnityEngine;
using static Carousel.Shapes;

namespace Carousel
{
    public sealed partial class Stage
    {
        public const int SpeakerTarget = -11;
        Transform cabinet, bassLow, bassHigh, led, damage;
        readonly Vector3 cabinetBase = V(2.25f, .015f, -5.42f);
        bool radioPresent, broken, playingTrack, dancing;
        float musicBeat;

        void BuildSpeaker()
        {
            cabinet = Group(transform, "Колонка", cabinetBase);
            var model = ModelLibrary.Load("Speaker");
            model.Attach("cabinet", cabinet);
            bassLow = model.Attach("bass0", cabinet);
            bassHigh = model.Attach("bass1", cabinet);
            led = model.Attach("indicator", cabinet);
            damage = model.Attach("damage", cabinet);
            SpeakerState(false,false,false);
        }

        public void SpeakerState(bool present, bool smashed, bool playing)
        {
            radioPresent = present;
            broken = smashed;
            playingTrack = playing;
            dancing = false;
            led.gameObject.SetActive(!broken);
            damage.gameObject.SetActive(broken);
        }

        public float RadioGain => Mathf.Min(.82f, 4.1f / Mathf.Max(1, (Eye.transform.position - cabinet.position).magnitude));

        public void AnimateSpeaker(float songTime, float bpm, float offset)
        {
            dancing = radioPresent && !broken && playingTrack && songTime >= 0;
            musicBeat = (songTime - offset) * (bpm > 0 ? bpm : 114) / 60f;
        }

        void PoseSpeaker()
        {
            float phase = musicBeat * Mathf.PI;
            float hop = dancing ? Mathf.Abs(Mathf.Sin(phase)) : 0;
            float lean = dancing ? Mathf.Sin(phase) * 8 : 0;
            cabinet.localPosition = cabinetBase + Vector3.up * (.23f * hop * hop);
            cabinet.localRotation = Quaternion.Euler(broken ? 5 : -5 * hop, -18, broken ? -9 : lean);
            float squash = dancing ? Mathf.Max(0, 1 - 2 * hop) : 0;
            cabinet.localScale = V(1 + .07f * squash, 1 - .09f * squash + .025f * hop, 1 + .035f * squash);
            bassLow.localScale = V(1,1,broken ? .42f : 1 + hop * .80f);
            bassHigh.localRotation = Quaternion.Euler(broken ? -20 : 0, broken ? 12 : 0, 0);
            bassHigh.localScale = V(1,1,1 + hop * .62f);
        }

        float SpeakerDistance(Vector3 eye, Vector3 ray)
        {
            if (!radioPresent || broken) return float.PositiveInfinity;
            var o = cabinet.InverseTransformPoint(eye);
            var d = cabinet.InverseTransformPoint(eye + ray) - o;
            return AimSurface.BoxDistance(o, d, V(-.59f, .04f, -.4f), V(.59f, 2.65f, .48f));
        }
    }
}
