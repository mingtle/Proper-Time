using UnityEngine;

namespace ProperTime.Ship
{
    public enum SasMode { Off, Stability, Prograde, Retrograde, RadialOut, RadialIn, Normal, AntiNormal, SurfaceRetrograde }

    /// <summary>
    /// 우주선 자세(회전) 물리. 강체 회전: 토크 τ = I·α (주축 관성 모멘트, 우주선 좌표계).
    /// 자세 제어는 반작용 휠(최대 토크 제한)로 하고, SAS는 목표 방향으로 향하는 PD 제어기.
    /// 엔진 추력 방향 = 우주선 +Y (갑판 아래 엔진이 위로 민다).
    /// 방향은 유니티 월드 축 기준 (물리 좌표와 축만 바뀐 관계라 시간에 따라 변하지 않는다).
    /// </summary>
    public sealed class ShipAttitude
    {
        public Quaternion Rotation = Quaternion.identity;
        public Vector3 AngularVelocity;          // 월드 좌표 [rad/s]
        public Vector3 Inertia;                  // 주축 관성 모멘트 (우주선 좌표) [kg·m²]
        public float MaxTorque;                  // 반작용 휠 [N·m]
        public float MaxRate = 0.8f;             // SAS 최대 회전 속도 [rad/s]
        public SasMode Mode = SasMode.Stability;

        public Vector3 ThrustAxis => Rotation * Vector3.up;

        public ShipAttitude(float mass, Vector3 size, float maxTorque)
        {
            SetMass(mass, size);
            MaxTorque = maxTorque;
        }

        /// <summary>직육면체 관성 모멘트: Ixx = m(y² + z²)/12 ... (짐·연료가 늘면 회전이 둔해진다)</summary>
        public void SetMass(float mass, Vector3 size)
        {
            Inertia = new Vector3(
                mass * (size.y * size.y + size.z * size.z) / 12f,
                mass * (size.x * size.x + size.z * size.z) / 12f,
                mass * (size.x * size.x + size.y * size.y) / 12f);
        }

        /// <summary>
        /// 한 스텝 진행. pilotInput = 조종 입력 (x 피치, y 요, z 롤, −1~1, 우주선 좌표).
        /// targetAxis = SAS가 추력축(+Y)을 맞출 방향 (null이면 회전만 멈춘다).
        /// </summary>
        public void Step(float dt, Vector3 pilotInput, Vector3? targetAxis)
        {
            Vector3 localOmega = Quaternion.Inverse(Rotation) * AngularVelocity;
            Vector3 torque;

            if (pilotInput.sqrMagnitude > 1e-4f)
            {
                torque = pilotInput * MaxTorque; // 조종사 입력이 우선
            }
            else if (Mode == SasMode.Off)
            {
                torque = Vector3.zero;
            }
            else
            {
                // 목표 각속도: 추력축 오차 각도에 비례 (가까워질수록 천천히), 그 외 축은 0
                Vector3 desiredLocal = Vector3.zero;
                if (targetAxis.HasValue && targetAxis.Value.sqrMagnitude > 1e-8f)
                {
                    Vector3 axisLocal = Quaternion.Inverse(Rotation) * targetAxis.Value.normalized;
                    Vector3 errAxis = Vector3.Cross(Vector3.up, axisLocal); // 크기 = sin(오차각)
                    float angle = Mathf.Atan2(errAxis.magnitude, Vector3.Dot(Vector3.up, axisLocal));
                    if (errAxis.sqrMagnitude > 1e-10f)
                        desiredLocal = errAxis.normalized * Mathf.Min(angle * 1.5f, MaxRate);
                    else if (angle > 3f) desiredLocal = Vector3.right * MaxRate; // 정반대면 아무 축으로나 돈다
                    desiredLocal.y = 0; // 추력축 둘레 회전(스핀)은 멈춘다
                }
                // 필요한 각가속도 → 토크 (속도 오차를 약 0.4초에 줄이도록)
                Vector3 alpha = (desiredLocal - localOmega) / 0.4f;
                torque = Vector3.Scale(alpha, Inertia);
            }

            torque = Vector3.ClampMagnitude(torque, MaxTorque);
            // α = I⁻¹τ (주축 좌표). 자이로 효과(ω×Iω)는 저속 회전이라 생략
            Vector3 alphaLocal = new Vector3(torque.x / Inertia.x, torque.y / Inertia.y, torque.z / Inertia.z);
            localOmega += alphaLocal * dt;
            AngularVelocity = Rotation * localOmega;

            float w = localOmega.magnitude;
            if (w > 1e-7f)
                Rotation = (Rotation * Quaternion.AngleAxis(w * dt * Mathf.Rad2Deg, localOmega / w)).normalized;
        }

        /// <summary>고배속에서는 회전을 멈추고, SAS 방향이 있으면 즉시 맞춘다 (KSP와 같은 규칙).</summary>
        public void SnapForWarp(Vector3? targetAxis)
        {
            AngularVelocity = Vector3.zero;
            if (Mode != SasMode.Off && targetAxis.HasValue && targetAxis.Value.sqrMagnitude > 1e-8f)
                Rotation = Quaternion.FromToRotation(ThrustAxis, targetAxis.Value.normalized) * Rotation;
        }
    }
}
