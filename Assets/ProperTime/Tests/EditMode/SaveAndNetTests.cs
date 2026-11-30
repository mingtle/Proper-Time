using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Threading;
using NUnit.Framework;
using ProperTime.Game;
using ProperTime.Net;
using ProperTime.Ship;
using Unity.Mathematics;
using UnityEngine;

namespace ProperTime.Tests
{
    public class SaveAndNetTests
    {
        private static WorldState Sample()
        {
            var s = new WorldState
            {
                WorldName = "Test Raft", GalaxySeed = 20261130, Time = 1.234567890123e9, ShipClock = 1.2e9, WarpIndex = 3,
                StarIsSun = false, StarSector = new int3(817, -1, 2), StarIndex = 85,
                ShipPos = new double3(1.4959787070001e11, -2.5e7, 3.3e3), ShipVel = new double3(29780.123456789, 7.5, -0.25),
                Rotation = Quaternion.Euler(10, 20, 30), AngularVelocity = new Vector3(0.1f, 0, -0.2f), SasMode = 2, Throttle = 0.5f,
                Rcs = new Vector3(0, 1, 0), LandedBody = 3, LandedOffset = new double3(6.371e6, 0, 1), TouchdownSpeed = 2.5, TargetIndex = 4,
                Health = 0.75, Battery = 1e7, DeltaVUsed = 12345, Autopilot = true, ApTarget = 4, ApStart = 1e9, ApDuration = 4e5,
                ApOrbitRadius = 3.6e6, ApMaxAccel = 9.8, ApP0 = new double3(1, 2, 3), ApV1 = new double3(4, 5, 6),
                Cruise = true, CrIsSun = true, CrBody = 2, CrEnd = new double3(4e16, 0, 0), CrAccel = 0.98, CrStartTime = 5e8,
                Drilling = true, DebrisHooked = 2, GameOver = false, Won = true, DeathCause = "none",
            };
            for (int i = 0; i < s.Resources.Length; i++) s.Resources[i] = 100.5 * (i + 1);
            s.DeckCells.Add(new int2(-2, -2)); s.DeckCells.Add(new int2(3, 1));
            s.Modules.Add((new int2(1, 1), (int)ModuleType.Reactor));
            s.Objectives[0] = true; s.Objectives[4] = true;
            s.CrewNames.Add("Captain"); s.CrewNames.Add("한글 이름");
            return s;
        }

        private static void AssertSame(WorldState a, WorldState b)
        {
            Assert.AreEqual(a.WorldName, b.WorldName);
            Assert.AreEqual(a.Time, b.Time);                 // double 비트 단위로 정확히 같아야 한다
            Assert.AreEqual(a.ShipPos, b.ShipPos);
            Assert.AreEqual(a.ShipVel, b.ShipVel);
            Assert.AreEqual(a.StarSector, b.StarSector);
            Assert.AreEqual(a.Rotation, b.Rotation);
            Assert.AreEqual(a.LandedOffset, b.LandedOffset);
            CollectionAssert.AreEqual(a.Resources, b.Resources);
            CollectionAssert.AreEqual(a.DeckCells, b.DeckCells);
            CollectionAssert.AreEqual(a.Modules, b.Modules);
            CollectionAssert.AreEqual(a.Objectives, b.Objectives);
            CollectionAssert.AreEqual(a.CrewNames, b.CrewNames);
            Assert.AreEqual(a.ApV1, b.ApV1);
            Assert.AreEqual(a.CrEnd, b.CrEnd);
            Assert.AreEqual(a.Won, b.Won);
        }

        [Test]
        public void WorldState_RoundTripsExactly()
        {
            var a = Sample();
            AssertSame(a, WorldState.FromBytes(a.ToBytes()));
        }

        [Test]
        public void SaveFile_RoundTrip_KeepsBackup_AndRejectsGarbage()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ProperTimeSaveTest_" + Guid.NewGuid().ToString("N"));
            SaveFiles.FolderOverride = dir;
            try
            {
                var a = Sample();
                SaveFiles.Save(a);
                a.Time += 100;
                SaveFiles.Save(a);
                AssertSame(a, SaveFiles.Load("Test Raft"));
                Assert.IsTrue(File.Exists(SaveFiles.PathFor("Test Raft") + ".bak"), "직전 저장본 보관");
                var list = SaveFiles.List();
                Assert.AreEqual(1, list.Count);
                Assert.AreEqual("Test Raft", list[0].WorldName);

                File.WriteAllText(Path.Combine(dir, "junk" + SaveFiles.Extension), "not a save");
                Assert.Throws<InvalidDataException>(() => SaveFiles.Load("junk"));
                Assert.AreEqual(1, SaveFiles.List().Count, "망가진 파일은 목록에서 빠진다");
                Assert.AreEqual("a_b", SaveFiles.SafeFileName("a/b"));
            }
            finally
            {
                SaveFiles.FolderOverride = null;
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        private static bool WaitFor(Func<bool> cond, int ms = 4000)
        {
            var end = DateTime.UtcNow.AddMilliseconds(ms);
            while (DateTime.UtcNow < end) { if (cond()) return true; Thread.Sleep(10); }
            return cond();
        }

        [Test]
        public void Network_SixPlayersMax_MessagesFlowBothWays()
        {
            using var host = NetSession.StartHost(0, IPAddress.Loopback);
            var clients = new List<NetSession>();
            try
            {
                for (int i = 0; i < 5; i++)
                {
                    var c = NetSession.Join("127.0.0.1", host.Port);
                    Assert.IsTrue(WaitFor(() => c.State == NetSession.ClientState.Connected), $"client {i} connects");
                    clients.Add(c);
                }
                Assert.IsTrue(WaitFor(() => host.PeerCount == 5), "호스트 + 5명 = 6명");

                // 7번째 사람(6번째 참가자)은 거절
                var extra = NetSession.Join("127.0.0.1", host.Port);
                clients.Add(extra);
                NetSession.Message rejected = default;
                Assert.IsTrue(WaitFor(() => extra.TryReceive(out rejected)), "거절 메시지 수신");
                Assert.AreEqual(MessageKind.Reject, rejected.Kind);
                StringAssert.Contains("full", System.Text.Encoding.UTF8.GetString(rejected.Payload));
                Assert.AreEqual(5, host.PeerCount);

                // 참가자 → 호스트
                clients[2].SendToHost(MessageKind.Command, new byte[] { 42, 7 });
                NetSession.Message got = default;
                Assert.IsTrue(WaitFor(() => host.TryReceive(out got)));
                Assert.AreEqual(MessageKind.Command, got.Kind);
                CollectionAssert.AreEqual(new byte[] { 42, 7 }, got.Payload);

                // 호스트 → 모두 (큰 스냅샷)
                var big = Sample().ToBytes();
                host.Broadcast(MessageKind.Snapshot, big);
                for (int i = 0; i < 5; i++)
                {
                    NetSession.Message m = default;
                    Assert.IsTrue(WaitFor(() => clients[i].TryReceive(out m)), $"client {i} gets snapshot");
                    Assert.AreEqual(MessageKind.Snapshot, m.Kind);
                    AssertSame(Sample(), WorldState.FromBytes(m.Payload));
                }

                // 한 명이 나가면 호스트가 알아챈다
                clients[0].Dispose();
                NetSession.PeerEvent ev = default;
                bool sawLeave = WaitFor(() => { while (host.TryPeerEvent(out ev)) if (!ev.Connected) return true; return false; });
                Assert.IsTrue(sawLeave, "퇴장 감지");
                Assert.AreEqual(4, host.PeerCount);
            }
            finally
            {
                foreach (var c in clients) c.Dispose();
            }
        }

        [Test]
        public void Rcs_BurnsHydrogenAtIspRate_AndCrewMultipliesConsumption()
        {
            var s = new ShipSystems();
            double h = s.Amount[Resource.Hydrogen];
            s.BurnRcs(1.0, 10);
            // ṁ = F/(Isp·g0) = 16000 / (250·9.80665) ≈ 6.53 kg/s
            Assert.AreEqual(h - 65.26, s.Amount[Resource.Hydrogen], 0.05);
            Assert.AreEqual(0.4, ShipSystems.RcsThrust / s.TotalMass, 0.05, "약 0.4 m/s²");

            var six = new ShipSystems { Crew = 6, CabinCrew = 6 };
            six.Amount[Resource.Oxygen] = 100;
            six.Tick(86400, new ShipEnvironment { StarFlux = 1361 });
            Assert.AreEqual(100 - 0.84 * 6, six.Amount[Resource.Oxygen], 1e-6, "6명이면 산소 6배");
        }

        [Test]
        public void ContentHash_ChangesWithModules()
        {
            var a = new ShipSystems();
            var b = new ShipSystems();
            Assert.AreEqual(a.ContentHash, b.ContentHash);
            b.Amount[Resource.Metal] = 500;
            b.Build(ModuleType.Solar);
            Assert.AreNotEqual(a.ContentHash, b.ContentHash);
        }
    }
}
