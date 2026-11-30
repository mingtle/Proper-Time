using System;
using System.Collections.Generic;
using System.IO;
using Unity.Mathematics;
using UnityEngine;

namespace ProperTime.Game
{
    /// <summary>
    /// 세계 전체 상태. 저장 파일과 멀티플레이 동기화(스냅샷)가 같은 형식을 쓴다.
    /// double 값을 그대로 이진으로 기록한다 — 태양에서 1.5억 km 떨어진 우주선 위치도 오차 없이 복원된다.
    /// </summary>
    public sealed class WorldState
    {
        public const int FormatVersion = 3; // 2: 승무원 개인 상태 추가 (1도 읽을 수 있다)

        public string WorldName = "New World";
        public ulong GalaxySeed;
        public double Time, ShipClock;
        public int WarpIndex;

        // 현재 항성계
        public bool StarIsSun = true;
        public int3 StarSector;
        public int StarIndex;

        // 우주선
        public double3 ShipPos, ShipVel;
        public Quaternion Rotation = Quaternion.identity;
        public Vector3 AngularVelocity;
        public int SasMode;
        public float Throttle;
        public Vector3 Rcs;
        public int LandedBody = -1;
        public double3 LandedOffset;
        public double TouchdownSpeed, TouchdownTilt;
        public int TargetIndex;

        // 자원·모듈
        public double[] Resources = new double[Enum.GetValues(typeof(ProperTime.Ship.Resource)).Length];
        public double Health = 1, Battery, DeltaVUsed;
        public List<int2> DeckCells = new List<int2>();
        public List<(int2 cell, int type)> Modules = new List<(int2, int)>();

        // 자동 조종 (항성계 안)
        public bool Autopilot;
        public int ApTarget;
        public double ApStart, ApDuration, ApOrbitRadius, ApMaxAccel;
        public double3 ApP0, ApV0, ApP1, ApV1;

        // 항성 간 항해
        public bool Cruise;
        public bool CrIsSun;
        public int3 CrSector;
        public int CrIndex, CrBody;
        public double3 CrStart, CrEnd, CrTargetLocal;
        public double CrAccel, CrStartTime, CrShipClockStart, CrMass0, CrAntimatter0, CrArrivalRadius;

        // 진행
        public bool Drilling;
        public int DebrisHooked;
        public bool[] Objectives = new bool[9];
        public bool GameOver, Won;
        public string DeathCause = "";
        public List<string> CrewNames = new List<string>();
        public List<ProperTime.Player.PlayerState> Crew = new List<ProperTime.Player.PlayerState>(); // 승무원 개인 상태 (이름별)
        public List<int2> Broken = new List<int2>(); // 고장 난 모듈 칸
        public List<string> Unlocked = new List<string>();   // 연구한 기술
        public List<string> Looted = new List<string>();     // 이미 뒤진 버려진 정거장 (천체 이름)

        public void Write(BinaryWriter w)
        {
            w.Write(WorldName ?? "");
            w.Write(GalaxySeed);
            w.Write(Time); w.Write(ShipClock); w.Write(WarpIndex);
            w.Write(StarIsSun); Write(w, StarSector); w.Write(StarIndex);
            Write(w, ShipPos); Write(w, ShipVel);
            Write(w, Rotation); Write(w, AngularVelocity);
            w.Write(SasMode); w.Write(Throttle); Write(w, Rcs);
            w.Write(LandedBody); Write(w, LandedOffset); w.Write(TouchdownSpeed); w.Write(TouchdownTilt);
            w.Write(TargetIndex);

            w.Write(Resources.Length); foreach (var r in Resources) w.Write(r);
            w.Write(Health); w.Write(Battery); w.Write(DeltaVUsed);
            w.Write(DeckCells.Count); foreach (var c in DeckCells) { w.Write(c.x); w.Write(c.y); }
            w.Write(Modules.Count); foreach (var (c, t) in Modules) { w.Write(c.x); w.Write(c.y); w.Write(t); }

            w.Write(Autopilot);
            if (Autopilot)
            {
                w.Write(ApTarget); w.Write(ApStart); w.Write(ApDuration); w.Write(ApOrbitRadius); w.Write(ApMaxAccel);
                Write(w, ApP0); Write(w, ApV0); Write(w, ApP1); Write(w, ApV1);
            }
            w.Write(Cruise);
            if (Cruise)
            {
                w.Write(CrIsSun); Write(w, CrSector); w.Write(CrIndex); w.Write(CrBody);
                Write(w, CrStart); Write(w, CrEnd); Write(w, CrTargetLocal);
                w.Write(CrAccel); w.Write(CrStartTime); w.Write(CrShipClockStart);
                w.Write(CrMass0); w.Write(CrAntimatter0); w.Write(CrArrivalRadius);
            }

            w.Write(Drilling); w.Write(DebrisHooked);
            w.Write(Objectives.Length); foreach (var o in Objectives) w.Write(o);
            w.Write(GameOver); w.Write(Won); w.Write(DeathCause ?? "");
            w.Write(CrewNames.Count); foreach (var n in CrewNames) w.Write(n ?? "");
            w.Write(Crew.Count); foreach (var p in Crew) p.Write(w);
            w.Write(Broken.Count); foreach (var c in Broken) { w.Write(c.x); w.Write(c.y); }
            // 형식 3: 가방 칸, 연구, 정거장
            w.Write(Crew.Count); foreach (var p in Crew) p.WriteExtra(w);
            w.Write(Unlocked.Count); foreach (var u in Unlocked) w.Write(u);
            w.Write(Looted.Count); foreach (var l in Looted) w.Write(l);
        }

        public static WorldState Read(BinaryReader r)
        {
            var s = new WorldState
            {
                WorldName = r.ReadString(),
                GalaxySeed = r.ReadUInt64(),
                Time = r.ReadDouble(), ShipClock = r.ReadDouble(), WarpIndex = r.ReadInt32(),
                StarIsSun = r.ReadBoolean(), StarSector = ReadInt3(r), StarIndex = r.ReadInt32(),
                ShipPos = ReadDouble3(r), ShipVel = ReadDouble3(r),
                Rotation = ReadQuaternion(r), AngularVelocity = ReadVector3(r),
                SasMode = r.ReadInt32(), Throttle = r.ReadSingle(), Rcs = ReadVector3(r),
                LandedBody = r.ReadInt32(), LandedOffset = ReadDouble3(r), TouchdownSpeed = r.ReadDouble(), TouchdownTilt = r.ReadDouble(),
                TargetIndex = r.ReadInt32(),
            };
            int nr = r.ReadInt32();
            s.Resources = new double[Math.Max(nr, Enum.GetValues(typeof(ProperTime.Ship.Resource)).Length)];
            for (int i = 0; i < nr; i++) s.Resources[i] = r.ReadDouble();
            s.Health = r.ReadDouble(); s.Battery = r.ReadDouble(); s.DeltaVUsed = r.ReadDouble();
            int nc = r.ReadInt32();
            for (int i = 0; i < nc; i++) s.DeckCells.Add(new int2(r.ReadInt32(), r.ReadInt32()));
            int nm = r.ReadInt32();
            for (int i = 0; i < nm; i++) s.Modules.Add((new int2(r.ReadInt32(), r.ReadInt32()), r.ReadInt32()));

            s.Autopilot = r.ReadBoolean();
            if (s.Autopilot)
            {
                s.ApTarget = r.ReadInt32(); s.ApStart = r.ReadDouble(); s.ApDuration = r.ReadDouble();
                s.ApOrbitRadius = r.ReadDouble(); s.ApMaxAccel = r.ReadDouble();
                s.ApP0 = ReadDouble3(r); s.ApV0 = ReadDouble3(r); s.ApP1 = ReadDouble3(r); s.ApV1 = ReadDouble3(r);
            }
            s.Cruise = r.ReadBoolean();
            if (s.Cruise)
            {
                s.CrIsSun = r.ReadBoolean(); s.CrSector = ReadInt3(r); s.CrIndex = r.ReadInt32(); s.CrBody = r.ReadInt32();
                s.CrStart = ReadDouble3(r); s.CrEnd = ReadDouble3(r); s.CrTargetLocal = ReadDouble3(r);
                s.CrAccel = r.ReadDouble(); s.CrStartTime = r.ReadDouble(); s.CrShipClockStart = r.ReadDouble();
                s.CrMass0 = r.ReadDouble(); s.CrAntimatter0 = r.ReadDouble(); s.CrArrivalRadius = r.ReadDouble();
            }

            s.Drilling = r.ReadBoolean(); s.DebrisHooked = r.ReadInt32();
            int no = r.ReadInt32();
            s.Objectives = new bool[Math.Max(no, 9)];
            for (int i = 0; i < no; i++) s.Objectives[i] = r.ReadBoolean();
            s.GameOver = r.ReadBoolean(); s.Won = r.ReadBoolean(); s.DeathCause = r.ReadString();
            int nn = r.ReadInt32();
            for (int i = 0; i < nn; i++) s.CrewNames.Add(r.ReadString());
            if (r.BaseStream.Position < r.BaseStream.Length) // 형식 1 저장 파일에는 없다
            {
                int ncrew = r.ReadInt32();
                for (int i = 0; i < ncrew; i++) s.Crew.Add(ProperTime.Player.PlayerState.Read(r));
            }
            if (r.BaseStream.Position < r.BaseStream.Length)
            {
                int nb = r.ReadInt32();
                for (int i = 0; i < nb; i++) s.Broken.Add(new int2(r.ReadInt32(), r.ReadInt32()));
            }
            if (r.BaseStream.Position < r.BaseStream.Length)
            {
                int ne = r.ReadInt32();
                for (int i = 0; i < ne; i++) { if (i < s.Crew.Count) s.Crew[i].ReadExtra(r); else new ProperTime.Player.PlayerState().ReadExtra(r); }
                int nu = r.ReadInt32();
                for (int i = 0; i < nu; i++) s.Unlocked.Add(r.ReadString());
                int nl = r.ReadInt32();
                for (int i = 0; i < nl; i++) s.Looted.Add(r.ReadString());
            }
            return s;
        }

        public byte[] ToBytes()
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms)) Write(w);
            return ms.ToArray();
        }

        public static WorldState FromBytes(byte[] data)
        {
            using var r = new BinaryReader(new MemoryStream(data));
            return Read(r);
        }

        // ---- 도우미 ----
        public static void Write(BinaryWriter w, double3 v) { w.Write(v.x); w.Write(v.y); w.Write(v.z); }
        public static void Write(BinaryWriter w, int3 v) { w.Write(v.x); w.Write(v.y); w.Write(v.z); }
        public static void Write(BinaryWriter w, Vector3 v) { w.Write(v.x); w.Write(v.y); w.Write(v.z); }
        public static void Write(BinaryWriter w, Quaternion q) { w.Write(q.x); w.Write(q.y); w.Write(q.z); w.Write(q.w); }
        public static double3 ReadDouble3(BinaryReader r) => new double3(r.ReadDouble(), r.ReadDouble(), r.ReadDouble());
        public static int3 ReadInt3(BinaryReader r) => new int3(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
        public static Vector3 ReadVector3(BinaryReader r) => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        public static Quaternion ReadQuaternion(BinaryReader r) => new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
    }

    /// <summary>
    /// 저장 파일: [매직 "PTSV"][형식 버전][WorldState]. 위치: (persistentDataPath)/Saves/(세계 이름).ptsave
    /// 쓰기 도중 꺼져도 망가지지 않도록 임시 파일에 쓴 뒤 교체하고, 직전 저장본은 .bak으로 남긴다.
    /// </summary>
    public static class SaveFiles
    {
        private static readonly byte[] Magic = { (byte)'P', (byte)'T', (byte)'S', (byte)'V' };
        public const string Extension = ".ptsave";
        public static string FolderOverride; // 테스트용

        public static string Folder => FolderOverride ?? Path.Combine(Application.persistentDataPath, "Saves");

        public struct Info
        {
            public string WorldName, FileName;
            public DateTime SavedAt;
            public double GalaxyTime;
            public bool AtSun;
            public int Crew;
        }

        public static string SafeFileName(string world)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var chars = (string.IsNullOrWhiteSpace(world) ? "World" : world.Trim()).ToCharArray();
            for (int i = 0; i < chars.Length; i++) if (Array.IndexOf(invalid, chars[i]) >= 0) chars[i] = '_';
            return new string(chars);
        }

        public static string PathFor(string world) => Path.Combine(Folder, SafeFileName(world) + Extension);

        public static void Save(WorldState s)
        {
            Directory.CreateDirectory(Folder);
            string path = PathFor(s.WorldName), tmp = path + ".tmp";
            using (var f = File.Create(tmp))
            using (var w = new BinaryWriter(f))
            {
                w.Write(Magic);
                w.Write(WorldState.FormatVersion);
                s.Write(w);
            }
            if (File.Exists(path)) File.Replace(tmp, path, path + ".bak");
            else File.Move(tmp, path);
        }

        public static WorldState Load(string fileNameOrWorld)
        {
            string path = fileNameOrWorld.EndsWith(Extension) ? Path.Combine(Folder, fileNameOrWorld) : PathFor(fileNameOrWorld);
            using var f = File.OpenRead(path);
            using var r = new BinaryReader(f);
            var magic = r.ReadBytes(4);
            for (int i = 0; i < 4; i++) if (magic[i] != Magic[i]) throw new InvalidDataException("Not a Proper Time save file");
            int version = r.ReadInt32();
            if (version > WorldState.FormatVersion) throw new InvalidDataException($"Save is from a newer version ({version})");
            return WorldState.Read(r);
        }

        public static List<Info> List()
        {
            var list = new List<Info>();
            if (!Directory.Exists(Folder)) return list;
            foreach (var path in Directory.GetFiles(Folder, "*" + Extension))
            {
                try
                {
                    var s = Load(Path.GetFileName(path));
                    list.Add(new Info
                    {
                        WorldName = s.WorldName, FileName = Path.GetFileName(path), SavedAt = File.GetLastWriteTime(path),
                        GalaxyTime = s.Time, AtSun = s.StarIsSun, Crew = s.CrewNames.Count,
                    });
                }
                catch (Exception e) { Debug.LogWarning($"[ProperTime] Skipping unreadable save {path}: {e.Message}"); }
            }
            list.Sort((a, b) => b.SavedAt.CompareTo(a.SavedAt));
            return list;
        }

        public static void Delete(string fileName)
        {
            string path = Path.Combine(Folder, fileName);
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
