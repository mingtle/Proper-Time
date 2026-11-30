using System.IO;
using System.Text;
using NUnit.Framework;
using ProperTime.Audio;
using UnityEngine;

namespace ProperTime.Tests
{
    /// <summary>
    /// 합성한 소리를 숫자로 검사한다 (사람이 듣기 전 기본 품질):
    ///   · 찢어지는 소리(클리핑) 없음 — 피크 0.95 이하
    ///   · 직류 성분 없음 — 스피커가 "툭" 하지 않게
    ///   · 크기가 고르다 — 가장 큰 100 ms 구간 RMS가 목표 근처
    /// 그리고 직접 들어 볼 수 있게 Tools/Sounds 에 WAV로 저장한다.
    /// </summary>
    public class SoundTests
    {
        private static (string name, AudioClip clip)[] AllClips()
        {
            var list = new System.Collections.Generic.List<(string, AudioClip)>
            {
                ("Engine", SoundBank.EngineLoop()), ("RCS", SoundBank.RcsLoop()), ("Wind", SoundBank.WindLoop()), ("Music", SoundBank.AmbientMusic()),
            };
            foreach (SoundId id in System.Enum.GetValues(typeof(SoundId))) list.Add((id.ToString(), SoundBank.Effect(id)));
            return list.ToArray();
        }

        [Test]
        public void Sounds_DoNotClip_HaveNoDcOffset_AndAreLevelMatched()
        {
            var report = new StringBuilder("name, seconds, peak, rms100ms, target\n");
            foreach (var (name, clip) in AllClips())
            {
                var data = new float[clip.samples];
                clip.GetData(data, 0);
                float peak = 0; double mean = 0;
                foreach (var v in data) { peak = Mathf.Max(peak, Mathf.Abs(v)); mean += v; }
                mean /= data.Length;
                float rms = SoundBank.ShortTermRms(data);
                float target = SoundBank.Loudness[name];
                report.AppendLine($"{name}, {clip.length:0.00}, {peak:0.000}, {rms:0.000}, {target:0.000}");
                Assert.LessOrEqual(peak, SoundBank.PeakLimit + 1e-3f, name + " 클리핑");
                Assert.Less(System.Math.Abs(mean), 0.01, name + " 직류 성분");
                // 피크 제한에 걸린 소리는 목표보다 작을 수 있다 (그래도 절반은 넘어야)
                Assert.That(rms, Is.InRange(target * 0.5f, target * 1.05f), name + " 크기");
            }
            string dir = Path.Combine(Application.dataPath, "..", "Tools", "Sounds");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "levels.csv"), report.ToString());
            foreach (var (name, clip) in AllClips()) File.WriteAllBytes(Path.Combine(dir, name + ".wav"), SoundBank.ToWav(clip));
        }
    }
}
