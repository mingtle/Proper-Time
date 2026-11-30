using System.Collections.Generic;
using ProperTime.Ship;
using Unity.Mathematics;
using UnityEngine;

namespace ProperTime.Player
{
    /// <summary>
    /// 갑판 배치: 발을 디딜 수 있는 칸과 부딪히는 물체(거주 모듈·조종석·건설한 모듈). 좌표 = 우주선 기준(m).
    /// </summary>
    public sealed class ShipLayout
    {
        public const float DeckTop = 0.15f;                      // 갑판 판 윗면 높이
        public static readonly Vector3 CockpitSeat = new Vector3(0, 1.0f, 1.6f);
        public static readonly Vector3 CockpitStand = new Vector3(0, DeckTop, 3.1f); // 조종석 앞에 서는 자리
        public readonly HashSet<int2> Deck = new HashSet<int2>();
        public readonly List<Bounds> Obstacles = new List<Bounds>();
        public bool Landed;                                       // 착륙 중: 갑판 아래 지면에도 설 수 있다
        public float GroundY = -ShipModel.LegHeight;              // 착륙 다리 바닥 = 지면 (근처는 평평하다고 근사)

        public static ShipLayout From(ShipSystems ship, bool landed)
        {
            var l = new ShipLayout { Landed = landed };
            foreach (var c in ship.DeckCells) l.Deck.Add(c);
            // 거주 모듈 (중앙 2×2칸 중 뒤쪽) + 유리 조종석
            l.Obstacles.Add(new Bounds(new Vector3(0, 1.5f, -0.7f), new Vector3(5.0f, 2.8f, 2.8f)));   // 눕힌 원통 거주 모듈
            l.Obstacles.Add(new Bounds(new Vector3(0, 1.0f, 1.2f), new Vector3(2.1f, 1.9f, 2.9f)));    // 통로 + 유리 돔 조종석
            foreach (var (cell, type) in ship.Modules)
            {
                if (type == ModuleType.Solar || ModuleSpec.All[type].Walkable) continue; // 기둥 하나뿐·낮은 것: 지나갈 수 있다
                Vector3 c = ShipModel.CellCenter(cell);
                l.Obstacles.Add(new Bounds(c + new Vector3(0, 1.0f, 0), new Vector3(2.0f, 1.8f, 2.0f)));
            }
            return l;
        }

        public bool OnDeck(Vector3 p)
        {
            var cell = new int2(Mathf.FloorToInt(p.x / ShipModel.CellSize), Mathf.FloorToInt(p.z / ShipModel.CellSize));
            return Deck.Contains(cell);
        }
    }

    /// <summary>
    /// 갑판 위 1인칭 캐릭터. 모든 좌표는 우주선 기준이라 우주선이 돌거나 가속해도 함께 움직인다.
    ///
    /// 중력은 "겉보기 중력" (우주선 기준에서 느끼는 가속도):
    ///   · 궤도·항해 중 엔진을 끄면 자유낙하 = 무중력 → 자석 부츠로 갑판에 붙어 걷는다
    ///   · 엔진을 켜면 추력 가속도만큼 갑판 쪽으로 눌린다 (1 g 항해 중이면 지구처럼 걷고 뛴다)
    ///   · 착륙하면 그 천체의 중력 (달 0.17 g에서는 높이 뛴다)
    /// 무중력에서 점프하면 갑판을 떠나 떠다니고, 안전줄(15 m)이 끌어당긴다.
    /// </summary>
    public sealed class DeckWalker
    {
        public const float EyeHeight = 1.65f, Radius = 0.35f;
        public const float WalkSpeed = 4.2f, RunSpeed = 7.5f, JumpHeight = 0.6f, TetherLength = 25f;
        public const float SelfReelSpeed = 2.2f, CrewPullSpeed = 6f, SuitThrust = 1.6f, SuitMaxSpeed = 3.5f;
        public const float ZeroGPushOff = 1.5f, MagbootThreshold = 0.5f; // [m/s], [m/s²]

        public Vector3 Position = new Vector3(0, ShipLayout.DeckTop, 4f); // 발 위치
        public Vector3 Velocity;
        public float Yaw, Pitch;
        public bool Grounded = true;
        public bool OnGround;            // 갑판이 아니라 착륙한 지면 위
        public float ApparentG;          // 최근 겉보기 중력 [m/s²]
        public bool Tethered;            // 안전줄이 팽팽함
        /// <summary>생명줄 고리: 갑판을 떠날 때 가장 가까운 갑판 가장자리(조금 안쪽)에 건다</summary>
        public Vector3 Anchor;
        public bool AnchorSet;
        public bool Floating => !Grounded && !OnGround;
        public bool Reeling;             // 이번 프레임에 줄을 감는 중

        public Vector3 Eye => Position + Vector3.up * EyeHeight;

        /// <summary>
        /// move = (오른쪽, 앞) 입력 −1~1, gravity = 겉보기 중력 (우주선 좌표, 보통 아래쪽 성분).
        /// </summary>
        public void Step(float dt, Vector2 move, bool jump, bool run, Vector3 gravity, ShipLayout layout)
        {
            bool wasOnDeck = Grounded && !OnGround;
            ApparentG = gravity.magnitude;
            // 갑판과 수직인 성분만 "누르는 힘"으로 쓴다 (옆으로 기울어진 가속은 미끄러지게)
            float down = -gravity.y;
            var rot = Quaternion.Euler(0, Yaw, 0);
            Vector3 wish = rot * new Vector3(move.x, 0, move.y);
            if (wish.sqrMagnitude > 1) wish.Normalize();
            float speed = run ? RunSpeed : WalkSpeed;

            if (Grounded)
            {
                // 걷기: 빠르게 원하는 속도에 맞춘다 (부츠·마찰)
                Vector3 target = wish * speed;
                Velocity.x = Mathf.MoveTowards(Velocity.x, target.x, 45f * dt);
                Velocity.z = Mathf.MoveTowards(Velocity.z, target.z, 45f * dt);
                Velocity.y = 0;
                Velocity += new Vector3(gravity.x, 0, gravity.z) * dt; // 옆으로 기운 가속도는 몸을 민다

                if (jump)
                {
                    // 중력이 있으면 정해진 높이만큼, 무중력이면 갑판을 밀고 떠오른다
                    Velocity.y = down > MagbootThreshold ? Mathf.Sqrt(2f * down * JumpHeight) : ZeroGPushOff;
                    Grounded = false;
                }
                else
                {
                    Vector3 next = Position + Velocity * dt;
                    bool support = OnGround || layout.OnDeck(next);
                    if (!support && down > MagbootThreshold) Grounded = false;          // 가장자리에서 떨어진다
                    else if (!support) { Velocity.x = Velocity.z = 0; next = Position; } // 무중력: 부츠가 갑판 끝에서 멈춘다
                    Position = next;
                }
            }

            if (!Grounded)
            {
                Velocity += gravity * dt;
                Velocity += wish * (speed * 0.25f * dt); // 약간의 공중 조절
                Position += Velocity * dt;
                Land(layout, down);
            }

            ResolveObstacles(layout);
            if (wasOnDeck && Floating && !AnchorSet) ClipAnchor(layout);
            if (Grounded) AnchorSet = false;
            ApplyTether(dt);
            Reeling = false;
        }

        /// <summary>갑판을 떠나는 순간 생명줄을 건다: 지금 위치에서 갑판 안쪽으로 0.6 m</summary>
        public void ClipAnchor(ShipLayout layout)
        {
            Vector3 flat = new Vector3(Position.x, 0, Position.z);
            Vector3 inward = flat.sqrMagnitude > 1e-4f ? -flat.normalized : Vector3.zero;
            Vector3 a = new Vector3(Position.x, ShipLayout.DeckTop, Position.z);
            for (int i = 0; i < 40 && !layout.OnDeck(a); i++) a += inward * 0.25f; // 갑판 밖이면 안쪽으로
            Anchor = a + inward * 0.6f;
            if (!layout.OnDeck(Anchor)) Anchor = a;
            AnchorSet = true;
        }

        /// <summary>줄 감기: 고리 쪽으로 끌려간다 (스스로 R = 느리게, 동료가 당기면 빠르게). 고리에 닿으면 부츠가 붙는다</summary>
        public void Reel(float speed, float dt, ShipLayout layout)
        {
            if (!Floating || !AnchorSet) return;
            Reeling = true;
            Vector3 target = Anchor + Vector3.up * 0.2f;
            Vector3 to = target - Position;
            float d = to.magnitude;
            Velocity = Vector3.MoveTowards(Velocity, to / Mathf.Max(d, 1e-4f) * Mathf.Min(speed, d * 3f), 12f * dt);
            if (d < 0.8f && layout.OnDeck(Anchor))
            {
                Position = Anchor;
                Velocity = Vector3.zero;
                Grounded = true;
                OnGround = false;
                AnchorSet = false;
            }
        }

        /// <summary>우주복 추진기 (질소 가스): 떠 있을 때 바라보는 쪽으로 조금씩 민다</summary>
        public void Thrust(Vector3 dir, float dt)
        {
            if (!Floating) return;
            Velocity += dir.normalized * SuitThrust * dt;
            if (Velocity.magnitude > SuitMaxSpeed) Velocity = Velocity.normalized * SuitMaxSpeed;
        }

        private void Land(ShipLayout layout, float down)
        {
            // 갑판 위로 내려오면 착지 (무중력에서도 부츠가 다시 붙는다)
            if (Velocity.y <= 0.01f && Position.y <= ShipLayout.DeckTop && Position.y > ShipLayout.DeckTop - 0.6f && layout.OnDeck(Position))
            {
                Position.y = ShipLayout.DeckTop;
                Velocity = new Vector3(Velocity.x, 0, Velocity.z);
                Grounded = true;
                OnGround = false;
                return;
            }
            // 무중력에서 떠다니다 갑판 윗면 쪽으로 다가오면 부츠가 끌어당긴다
            if (down <= MagbootThreshold && Position.y > ShipLayout.DeckTop && Position.y < ShipLayout.DeckTop + 0.3f
                && Velocity.y <= 0.3f && layout.OnDeck(Position))
            {
                Position.y = ShipLayout.DeckTop;
                Velocity = Vector3.zero;
                Grounded = true;
                OnGround = false;
                return;
            }
            // 착륙 중이면 갑판 밖으로 떨어져 지면에 선다
            if (layout.Landed && Position.y <= layout.GroundY && !layout.OnDeck(Position))
            {
                Position.y = layout.GroundY;
                Velocity = new Vector3(Velocity.x, 0, Velocity.z);
                Grounded = true;
                OnGround = true;
            }
        }

        private void ResolveObstacles(ShipLayout layout)
        {
            foreach (var b in layout.Obstacles)
            {
                float feet = Position.y, head = Position.y + EyeHeight + 0.15f;
                if (head < b.min.y || feet >= b.max.y - 0.05f) continue;
                // 수평 원(반지름 Radius)과 상자의 가장 가까운 점
                float cx = Mathf.Clamp(Position.x, b.min.x, b.max.x), cz = Mathf.Clamp(Position.z, b.min.z, b.max.z);
                float dx = Position.x - cx, dz = Position.z - cz;
                float d2 = dx * dx + dz * dz;
                if (d2 >= Radius * Radius) continue;
                if (d2 > 1e-8f)
                {
                    float d = Mathf.Sqrt(d2);
                    Position.x = cx + dx / d * Radius;
                    Position.z = cz + dz / d * Radius;
                }
                else
                {
                    // 상자 안: 가장 가까운 면으로 밀어낸다
                    float left = Position.x - b.min.x, right = b.max.x - Position.x, back = Position.z - b.min.z, front = b.max.z - Position.z;
                    float m = Mathf.Min(Mathf.Min(left, right), Mathf.Min(back, front));
                    if (m == left) Position.x = b.min.x - Radius;
                    else if (m == right) Position.x = b.max.x + Radius;
                    else if (m == back) Position.z = b.min.z - Radius;
                    else Position.z = b.max.z + Radius;
                }
            }
        }

        private void ApplyTether(float dt)
        {
            // 생명줄: 고리에서 25 m를 넘으면 줄이 팽팽해져 끌어당긴다 (바깥쪽 속도 제거 + 복원)
            if (!Floating) { Tethered = false; return; }
            if (!AnchorSet) { Anchor = new Vector3(0, ShipLayout.DeckTop, 0); AnchorSet = true; }
            Vector3 c = Position - Anchor;
            float d = c.magnitude;
            Tethered = d > TetherLength;
            if (!Tethered) return;
            Vector3 n = c / d;
            float outward = Vector3.Dot(Velocity, n);
            if (outward > 0) Velocity -= n * outward;
            Velocity -= n * (2f * (d - TetherLength)) * dt * 10f;
            Position -= n * Mathf.Min(d - TetherLength, 0.5f);
        }

        /// <summary>사다리: 착륙 다리 근처 지면에서 갑판 위로 올라간다</summary>
        public bool NearLadder() => OnGround && new Vector2(Mathf.Abs(Position.x), Mathf.Abs(Position.z)).magnitude < 10.5f; // 뗏목 밑 근처면 사다리를 잡는다

        public void ClimbToDeck()
        {
            Vector3 dir = new Vector3(Position.x, 0, Position.z).normalized;
            Position = new Vector3(dir.x * 3.6f, ShipLayout.DeckTop, dir.z * 3.6f);
            Velocity = Vector3.zero;
            Grounded = true;
            OnGround = false;
        }

        public bool NearCockpit() => Vector3.Distance(Position, ShipLayout.CockpitStand) < 2.2f && !OnGround;
    }
}
