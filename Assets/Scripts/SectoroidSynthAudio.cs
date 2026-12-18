using System.Collections.Generic;
using UnityEngine;

namespace Sectoroid
{
    public enum Sfx { Blip, CutStart, Capture, BigCapture, Split, Death, StageClear, GameOver, Start, Pause, FuseLit, Respawn, Warning, Back, Cursor }

    /// <summary>
    /// Every sound is synthesized at start-up from square waves and LFSR noise: one-shots, a
    /// carving buzz that loops while you cut (lower for a slow cut), and a crackle while the Fuse burns.
    /// </summary>
    public sealed class SectoroidSynthAudio
    {
        const int Rate = 44100;
        const float MasterVolume = 0.32f;
        const int OneShotVoices = 6;
        // Each one-shot gets its own source: a source's pitch applies to everything it is playing,
        // so a shared source would retune a sound still ringing when the next one starts.
        readonly AudioSource[] oneShots = new AudioSource[OneShotVoices];
        int nextVoice;
        readonly AudioSource drawLoop;
        readonly AudioSource fuseLoop;
        readonly Dictionary<Sfx, AudioClip> clips = new Dictionary<Sfx, AudioClip>();
        bool muted;

        public bool Muted
        {
            get => muted;
            set
            {
                muted = value;
                if (muted) { drawLoop.Stop(); fuseLoop.Stop(); }
            }
        }

        public SectoroidSynthAudio(GameObject host)
        {
            for (int i = 0; i < OneShotVoices; i++) oneShots[i] = Source(host, false);
            drawLoop = Source(host, true);
            fuseLoop = Source(host, true);

            clips[Sfx.Blip] = Tones("blip", 0.4f, 14f, (880f, 0.04f));
            clips[Sfx.CutStart] = Tones("cut", 0.35f, 18f, (523f, 0.03f), (784f, 0.04f));
            clips[Sfx.Capture] = Tones("capture", 0.5f, 6f, (659f, 0.05f), (880f, 0.05f), (1175f, 0.09f));
            clips[Sfx.BigCapture] = Tones("bigcapture", 0.55f, 4f, (523f, 0.05f), (659f, 0.05f), (784f, 0.05f), (1047f, 0.05f), (1319f, 0.14f));
            clips[Sfx.Split] = Tones("split", 0.6f, 3f, (784f, 0.07f), (988f, 0.07f), (1175f, 0.07f), (1568f, 0.07f), (0f, 0.03f), (1568f, 0.07f), (2093f, 0.2f));
            clips[Sfx.StageClear] = Tones("stageclear", 0.6f, 2.5f, (523f, 0.1f), (659f, 0.1f), (784f, 0.1f), (1047f, 0.16f), (0f, 0.05f), (988f, 0.1f), (1047f, 0.1f), (1319f, 0.1f), (1568f, 0.35f));
            clips[Sfx.GameOver] = Tones("gameover", 0.6f, 2f, (392f, 0.2f), (330f, 0.2f), (262f, 0.2f), (196f, 0.5f));
            clips[Sfx.Start] = Tones("start", 0.55f, 5f, (392f, 0.08f), (523f, 0.08f), (659f, 0.08f), (784f, 0.18f));
            clips[Sfx.Pause] = Tones("pause", 0.4f, 12f, (880f, 0.05f), (0f, 0.03f), (660f, 0.06f));
            clips[Sfx.Respawn] = Tones("respawn", 0.4f, 8f, (330f, 0.05f), (440f, 0.05f), (659f, 0.08f));
            clips[Sfx.Warning] = Tones("warning", 0.45f, 3f, (988f, 0.09f), (0f, 0.05f), (988f, 0.09f), (0f, 0.05f), (740f, 0.14f));
            clips[Sfx.Back] = Tones("back", 0.4f, 12f, (660f, 0.05f), (440f, 0.07f));
            clips[Sfx.Cursor] = Tones("cursor", 0.3f, 20f, (587f, 0.03f));
            clips[Sfx.FuseLit] = Noise("fuselit", 0.12f, 0.5f, 2600f, 2600f, 10f);
            clips[Sfx.Death] = Mix(Noise("deathnoise", 0.7f, 0.8f, 3200f, 140f, 3.5f), Sweep("deathsweep", 0.7f, 0.5f, 880f, 55f));

            drawLoop.clip = Buzz("drawbuzz", 0.5f, 110f);
            fuseLoop.clip = Noise("fusecrackle", 0.4f, 0.4f, 1800f, 1800f, 0f, crackle: true);
        }

        static AudioSource Source(GameObject host, bool loop)
        {
            AudioSource s = host.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.loop = loop;
            s.spatialBlend = 0f;
            s.volume = MasterVolume;
            return s;
        }

        public void Play(Sfx s, float pitch = 1f)
        {
            if (muted) return;
            AudioSource voice = null;
            for (int i = 0; i < OneShotVoices && voice == null; i++)
            {
                AudioSource v = oneShots[(nextVoice + i) % OneShotVoices];
                if (!v.isPlaying) voice = v;
            }
            if (voice == null) voice = oneShots[nextVoice]; // all busy: cut off the oldest in rotation
            nextVoice = (System.Array.IndexOf(oneShots, voice) + 1) % OneShotVoices;
            voice.Stop();
            voice.pitch = pitch;
            voice.PlayOneShot(clips[s], MasterVolume * 3f);
        }

        /// <summary>Called every frame: keeps the carving buzz and the Fuse crackle in step with the board.</summary>
        public void Drive(bool drawing, bool slow, bool moving, bool fuseBurning)
        {
            if (muted) return;
            bool buzz = drawing && moving;
            if (buzz && !drawLoop.isPlaying) drawLoop.Play();
            if (!buzz && drawLoop.isPlaying) drawLoop.Stop();
            drawLoop.pitch = slow ? 0.7f : 1.05f;
            drawLoop.volume = MasterVolume * 0.45f;

            if (fuseBurning && !fuseLoop.isPlaying) fuseLoop.Play();
            if (!fuseBurning && fuseLoop.isPlaying) fuseLoop.Stop();
            fuseLoop.pitch = 1.65f;
            fuseLoop.volume = MasterVolume * 0.55f;
        }

        public void Silence()
        {
            drawLoop.Stop();
            fuseLoop.Stop();
        }

        // ---- synthesis ----------------------------------------------------------------------

        static AudioClip Make(string name, float[] data)
        {
            AudioClip clip = AudioClip.Create(name, data.Length, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        /// <summary>Concatenated square-wave notes with a ring-off decay; frequency 0 is a rest.</summary>
        static AudioClip Tones(string name, float volume, float decay, params (float freq, float dur)[] notes)
        {
            var samples = new List<float>();
            foreach ((float freq, float dur) in notes)
            {
                int n = Mathf.CeilToInt(Rate * dur);
                int fade = Mathf.Min(n, Mathf.CeilToInt(Rate * 0.003f));
                float phase = 0f, step = freq / Rate;
                for (int i = 0; i < n; i++)
                {
                    if (freq <= 0f) { samples.Add(0f); continue; }
                    float t = i / (float)Rate;
                    float env = Mathf.Exp(-decay * t);
                    if (i >= n - fade) env *= (n - i) / (float)fade;
                    float wave = phase < 0.5f ? 1f : -1f;
                    phase += step;
                    if (phase >= 1f) phase -= 1f;
                    samples.Add(wave * env * volume * 0.5f);
                }
            }
            return Make(name, samples.ToArray());
        }

        /// <summary>A square wave gliding from one pitch to another.</summary>
        static AudioClip Sweep(string name, float volume, float dur, float f0, float f1)
        {
            int n = Mathf.CeilToInt(Rate * dur);
            var data = new float[n];
            float phase = 0f;
            for (int i = 0; i < n; i++)
            {
                float k = i / (float)n;
                float f = Mathf.Lerp(f0, f1, k * k);
                phase += f / Rate;
                if (phase >= 1f) phase -= 1f;
                data[i] = (phase < 0.5f ? 1f : -1f) * volume * 0.4f * (1f - k);
            }
            return Make(name, data);
        }

        /// <summary>
        /// 15-bit LFSR noise clocked at a rate that slides from clock0 to clock1 (lower = rougher).
        /// crackle adds random pops for a burning-fuse loop.
        /// </summary>
        static AudioClip Noise(string name, float volume, float dur, float clock0, float clock1, float decay, bool crackle = false)
        {
            int n = Mathf.CeilToInt(Rate * dur);
            var data = new float[n];
            int lfsr = 0x7fff;
            float clockPhase = 0f;
            float level = 1f;
            var rng = new System.Random(1234);
            float pop = 0f;
            for (int i = 0; i < n; i++)
            {
                float k = i / (float)n;
                clockPhase += Mathf.Lerp(clock0, clock1, k) / Rate;
                while (clockPhase >= 1f)
                {
                    clockPhase -= 1f;
                    int bit = (lfsr ^ (lfsr >> 1)) & 1;
                    lfsr = (lfsr >> 1) | (bit << 14);
                    level = (lfsr & 1) == 0 ? 1f : -1f;
                }
                float env = decay > 0f ? Mathf.Exp(-decay * k) : 1f;
                float s = level * env * volume * 0.35f;
                if (crackle)
                {
                    if (rng.NextDouble() < 0.0015) pop = 1f;
                    pop *= 0.995f;
                    s = s * 0.35f + level * pop * volume * 0.5f;
                }
                data[i] = s;
            }
            return Make(name, data);
        }

        /// <summary>A pulse-width-wobbled square loop for the carving buzz.</summary>
        static AudioClip Buzz(string name, float dur, float freq)
        {
            int n = Mathf.CeilToInt(Rate * dur);
            var data = new float[n];
            float phase = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float duty = 0.5f + 0.25f * Mathf.Sin(t * Mathf.PI * 2f * 4f);
                phase += freq / Rate;
                if (phase >= 1f) phase -= 1f;
                data[i] = (phase < duty ? 1f : -1f) * 0.22f;
            }
            return Make(name, data);
        }

        static AudioClip Mix(AudioClip a, AudioClip b)
        {
            var da = new float[a.samples];
            var db = new float[b.samples];
            a.GetData(da, 0);
            b.GetData(db, 0);
            var o = new float[Mathf.Max(da.Length, db.Length)];
            for (int i = 0; i < o.Length; i++)
                o[i] = (i < da.Length ? da[i] : 0f) + (i < db.Length ? db[i] : 0f);
            return Make(a.name + "+" + b.name, o);
        }
    }
}
