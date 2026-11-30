using System;
using UnityEngine;

namespace ProperTime.Audio
{
    public enum SoundId { Footstep, HookThrow, HookCatch, Build, Demolish, Chime, Alarm, Click, Crash, MeteorHit, Repair }

    /// <summary>
    /// 모든 소리를 실행 중에 합성한다 (녹음·외부 파일 없음 → 라이선스 문제 없음).
    /// 진공에서는 소리가 전달되지 않으므로, 들리는 소리는 모두 "몸을 타고 전해지는" 소리라고 본다:
    /// 갑판을 딛는 부츠, 선체를 울리는 엔진, 우주복 안의 경보음.
    /// </summary>
    public static class SoundBank
    {
        public const int Rate = 44100;
        private static System.Random _rng = new System.Random(12345);

        private static float Noise() => (float)(_rng.NextDouble() * 2 - 1);

        private static AudioClip Make(string name, float seconds, Func<int, float> sample, bool loop = false)
        {
            int n = Mathf.CeilToInt(seconds * Rate);
            var data = new float[n];
            for (int i = 0; i < n; i++) data[i] = sample(i);
            if (loop)
            {
                // 이음매 없이 반복되도록 끝 20 ms를 처음과 겹쳐 섞는다
                int fade = Rate / 50;
                for (int i = 0; i < fade; i++)
                {
                    float k = (float)i / fade;
                    data[i] = data[i] * k + data[n - fade + i] * (1 - k);
                }
                Array.Resize(ref data, n - fade);
                n -= fade;
            }
            Master(name, data, loop);
            var clip = AudioClip.Create(name, n, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        /// <summary>
        /// 소리마다 목표 크기 (가장 큰 100 ms 구간의 RMS). 귀로 듣는 크기를 고르게 맞춘다:
        /// 경보음(네모파)은 같은 RMS여도 귀에 크게 들려서 낮게, 클릭·발소리는 작게, 충돌은 크게.
        /// </summary>
        public static readonly System.Collections.Generic.Dictionary<string, float> Loudness = new System.Collections.Generic.Dictionary<string, float>
        {
            ["Engine"] = 0.22f, ["RCS"] = 0.12f, ["Wind"] = 0.14f, ["Music"] = 0.14f,
            ["Footstep"] = 0.14f, ["HookThrow"] = 0.16f, ["HookCatch"] = 0.2f, ["Build"] = 0.18f, ["Demolish"] = 0.2f,
            ["Chime"] = 0.16f, ["Alarm"] = 0.1f, ["Click"] = 0.1f, ["Crash"] = 0.3f, ["MeteorHit"] = 0.26f, ["Repair"] = 0.16f,
        };
        public const float PeakLimit = 0.95f;

        /// <summary>가장 큰 100 ms 구간의 RMS (짧은 소리도 공정하게 잰다)</summary>
        public static float ShortTermRms(float[] data)
        {
            int win = Mathf.Min(Rate / 10, data.Length);
            if (win <= 0) return 0;
            double sum = 0, best = 0;
            for (int i = 0; i < data.Length; i++)
            {
                sum += data[i] * data[i];
                if (i >= win) sum -= data[i - win] * data[i - win];
                if (i >= win - 1) best = System.Math.Max(best, sum / win);
            }
            return (float)System.Math.Sqrt(System.Math.Max(best, 0));
        }

        /// <summary>다듬기: 직류 성분 제거 → (한 번 소리) 2 ms 페이드 → 목표 크기 → 피크 제한</summary>
        private static void Master(string name, float[] data, bool loop)
        {
            int n = data.Length;
            if (n == 0) return;
            double mean = 0;
            foreach (var v in data) mean += v;
            mean /= n;
            for (int i = 0; i < n; i++) data[i] -= (float)mean;
            if (!loop)
            {
                int f = Mathf.Min(Rate / 500, n / 4);
                for (int i = 0; i < f; i++) { float k = (float)i / f; data[i] *= k; data[n - 1 - i] *= k; }
            }
            float rms = ShortTermRms(data), peak = 1e-6f;
            foreach (var v in data) peak = Mathf.Max(peak, Mathf.Abs(v));
            float target = Loudness.TryGetValue(name, out var t) ? t : 0.18f;
            float gain = rms > 1e-6f ? Mathf.Min(target / rms, PeakLimit / peak) : 0;
            for (int i = 0; i < n; i++) data[i] *= gain;
        }

        /// <summary>16비트 WAV 파일 내용 (직접 들어 보기용)</summary>
        public static byte[] ToWav(AudioClip clip)
        {
            var samples = new float[clip.samples * clip.channels];
            clip.GetData(samples, 0);
            using var ms = new System.IO.MemoryStream();
            using var w = new System.IO.BinaryWriter(ms);
            int bytes = samples.Length * 2;
            w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + bytes);
            w.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16); w.Write((short)1); w.Write((short)clip.channels);
            w.Write(clip.frequency); w.Write(clip.frequency * clip.channels * 2); w.Write((short)(clip.channels * 2)); w.Write((short)16);
            w.Write(System.Text.Encoding.ASCII.GetBytes("data")); w.Write(bytes);
            foreach (var v in samples) w.Write((short)Mathf.RoundToInt(Mathf.Clamp(v, -1f, 1f) * 32767));
            return ms.ToArray();
        }

        private static float Env(float t, float attack, float decay) => t < attack ? t / attack : Mathf.Exp(-(t - attack) / decay);

        // ---------------- 반복 소리 ----------------

        /// <summary>엔진 떨림: 갈색 잡음(저역) + 낮은 맥동. 선체를 타고 전해지는 진동</summary>
        public static AudioClip EngineLoop()
        {
            float brown = 0, lp = 0;
            return Make("Engine", 2f, i =>
            {
                brown = Mathf.Clamp(brown + Noise() * 0.06f, -1, 1) * 0.998f;
                lp += (brown - lp) * 0.05f;
                float t = i / (float)Rate;
                return lp * 0.8f + Mathf.Sin(2 * Mathf.PI * 41f * t) * 0.15f * (0.7f + 0.3f * Mathf.Sin(2 * Mathf.PI * 3f * t));
            }, loop: true);
        }

        /// <summary>RCS 분사: 고역 쉿 소리</summary>
        public static AudioClip RcsLoop()
        {
            float prev = 0;
            return Make("RCS", 1f, i => { float x = Noise(); float hp = x - prev; prev = x; return hp * 0.6f; }, loop: true);
        }

        /// <summary>바람 (숨 쉴 수 있는 대기에 착륙했을 때)</summary>
        public static AudioClip WindLoop()
        {
            float lp = 0;
            return Make("Wind", 4f, i =>
            {
                float t = i / (float)Rate;
                float gust = 0.5f + 0.5f * Mathf.Sin(2 * Mathf.PI * 0.25f * t) * Mathf.Sin(2 * Mathf.PI * 0.11f * t + 1);
                lp += (Noise() - lp) * (0.01f + 0.03f * gust);
                return lp * (0.4f + 0.6f * gust);
            }, loop: true);
        }

        /// <summary>
        /// 배경 음악: 느린 화음 패드 (가단조 진행 Am–F–C–G, 화음당 6초). 각 음은 배음 몇 개 + 느린 떨림.
        /// </summary>
        public static AudioClip AmbientMusic()
        {
            float[][] chords =
            {
                new[] { 220.00f, 261.63f, 329.63f, 110.00f },  // Am
                new[] { 174.61f, 220.00f, 261.63f, 87.31f },   // F
                new[] { 196.00f, 261.63f, 329.63f, 130.81f },  // C
                new[] { 196.00f, 246.94f, 293.66f, 98.00f },   // G
            };
            const float chordLen = 6f;
            float total = chordLen * chords.Length;
            return Make("Music", total, i =>
            {
                float t = i / (float)Rate;
                int c = (int)(t / chordLen) % chords.Length;
                float local = t - c * chordLen;
                // 화음 사이를 부드럽게: 앞뒤 1.5초 겹침
                float a = Mathf.Clamp01(local / 1.5f) * Mathf.Clamp01((chordLen - local) / 1.5f);
                float v = 0;
                foreach (var f in chords[c])
                {
                    float vib = 1 + 0.002f * Mathf.Sin(2 * Mathf.PI * 0.3f * t + f);
                    v += Mathf.Sin(2 * Mathf.PI * f * vib * t) * 0.5f + Mathf.Sin(2 * Mathf.PI * f * 2.003f * t) * 0.15f;
                }
                // 높은 별빛 같은 반짝임 (가끔)
                float sparkleT = t % 3.7f;
                v += Mathf.Sin(2 * Mathf.PI * 1318.5f * t) * 0.08f * Env(sparkleT, 0.01f, 0.6f);
                return v * a;
            }, loop: true);
        }

        // ---------------- 한 번 소리 ----------------

        public static AudioClip Effect(SoundId id)
        {
            switch (id)
            {
                case SoundId.Footstep:
                    return Make("Footstep", 0.18f, i => { float t = i / (float)Rate; return (Mathf.Sin(2 * Mathf.PI * 70 * t) * 0.8f + Noise() * 0.3f) * Env(t, 0.003f, 0.04f); });
                case SoundId.HookThrow:
                    return Make("HookThrow", 0.6f, i => { float t = i / (float)Rate; float f = 900 - 700 * t; return Mathf.Sin(2 * Mathf.PI * f * t) * 0.3f * Env(t, 0.02f, 0.25f) + Noise() * 0.2f * Env(t, 0.01f, 0.15f); });
                case SoundId.HookCatch:
                    return Make("HookCatch", 0.7f, i => { float t = i / (float)Rate; return (Mathf.Sin(2 * Mathf.PI * 180 * t) + Mathf.Sin(2 * Mathf.PI * 467 * t) * 0.5f + Mathf.Sin(2 * Mathf.PI * 1210 * t) * 0.25f) * Env(t, 0.002f, 0.18f); });
                case SoundId.Build:
                    return Make("Build", 0.5f, i => { float t = i / (float)Rate; float h = t % 0.16f; return (Mathf.Sin(2 * Mathf.PI * 620 * t) * 0.6f + Mathf.Sin(2 * Mathf.PI * 1540 * t) * 0.3f + Noise() * 0.2f) * Env(h, 0.002f, 0.04f); });
                case SoundId.Demolish:
                    return Make("Demolish", 0.6f, i => { float t = i / (float)Rate; return (Mathf.Sin(2 * Mathf.PI * (240 - 150 * t) * t) * 0.7f + Noise() * 0.4f) * Env(t, 0.004f, 0.2f); });
                case SoundId.Chime:
                    return Make("Chime", 0.9f, i => { float t = i / (float)Rate; float f = t < 0.12f ? 880 : 1318.5f; return Mathf.Sin(2 * Mathf.PI * f * t) * Env(t < 0.12f ? t : t - 0.12f, 0.005f, 0.3f); });
                case SoundId.Alarm:
                    return Make("Alarm", 0.8f, i => { float t = i / (float)Rate; float f = t % 0.4f < 0.2f ? 980 : 740; return Mathf.Sign(Mathf.Sin(2 * Mathf.PI * f * t)) * 0.35f * (t % 0.2f < 0.17f ? 1 : 0); });
                case SoundId.Click:
                    return Make("Click", 0.05f, i => { float t = i / (float)Rate; return Mathf.Sin(2 * Mathf.PI * 2000 * t) * Env(t, 0.001f, 0.01f); });
                case SoundId.Crash:
                    return Make("Crash", 1.5f, i => { float t = i / (float)Rate; return (Noise() * 0.8f + Mathf.Sin(2 * Mathf.PI * 55 * t) * 0.6f) * Env(t, 0.003f, 0.5f); });
                case SoundId.MeteorHit:
                    return Make("MeteorHit", 0.9f, i => { float t = i / (float)Rate; return (Noise() * 0.6f + Mathf.Sin(2 * Mathf.PI * 300 * t) * 0.5f + Mathf.Sin(2 * Mathf.PI * 2730 * t) * 0.2f) * Env(t, 0.001f, 0.12f); });
                case SoundId.Repair:
                    return Make("Repair", 0.7f, i => { float t = i / (float)Rate; float h = t % 0.22f; return Mathf.Sin(2 * Mathf.PI * 760 * t) * Env(h, 0.002f, 0.06f) + Mathf.Sin(2 * Mathf.PI * 1520 * t) * 0.3f * Env(h, 0.002f, 0.03f); });
                default:
                    return Make("Silence", 0.01f, i => 0);
            }
        }
    }
}
