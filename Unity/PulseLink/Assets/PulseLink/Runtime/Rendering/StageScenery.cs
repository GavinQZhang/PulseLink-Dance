using System;
using UnityEngine;
using UnityEngine.Serialization;

namespace PulseLink.UnityRuntime
{
    /// <summary>Editable stage visuals. The four lane references drive only the hit flash, not scoring or timing.</summary>
    [DisallowMultipleComponent]
    public sealed class StageScenery : MonoBehaviour
    {
        [FormerlySerializedAs("swingPad"), SerializeField] MeshRenderer downPad;
        [FormerlySerializedAs("tiltLeftPad"), SerializeField] MeshRenderer rightPad;
        [FormerlySerializedAs("tiltRightPad"), SerializeField] MeshRenderer leftPad;
        [FormerlySerializedAs("rotatePad"), SerializeField] MeshRenderer upPad;

        internal MeshRenderer Pad(int lane)
        {
            switch (lane)
            {
                case 0: return downPad;
                case 1: return rightPad;
                case 2: return leftPad;
                case 3: return upPad;
                default: throw new ArgumentOutOfRangeException(nameof(lane));
            }
        }
    }
}
