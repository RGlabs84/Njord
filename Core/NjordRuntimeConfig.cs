using UnityEngine;

namespace Njord.Core
{
    public class NjordRuntimeConfig
    {
        public static NjordRuntimeConfig Instance { get; } = new NjordRuntimeConfig();

        // Steering
        public float SteeringMultiplier => NjordConfig.SteeringMultiplier.Value;

        // Acceleration
        public float AccelerationMultiplier => NjordConfig.AccelerationMultiplier.Value;
        public float BaseForwardForce => NjordConfig.BaseForwardForce.Value;
        public float BaseReverseForce => NjordConfig.BaseReverseForce.Value;

        // Sails
        public float SailForwardForce => NjordConfig.SailForwardForce.Value;
        public float HalfSailForce => NjordConfig.HalfSailForce.Value;
        public float FullSailForce => NjordConfig.FullSailForce.Value;

        // Reverse kick
        public float ReverseKick => NjordConfig.ReverseKick.Value;

        // Wind
        public bool Wind_SystemEnable => NjordConfig.Wind_SystemEnable.Value;
        public bool Wind_AlwaysFull => NjordConfig.Wind_AlwaysFull.Value;
        public bool Wind_NoDeadZone => NjordConfig.Wind_NoDeadZone.Value;
        public bool Wind_BlendToFull => NjordConfig.Wind_BlendToFull.Value;
        public float Wind_BlendRate => NjordConfig.Wind_BlendRate.Value;
        public float Wind_GracePeriodDelay => NjordConfig.Wind_GracePeriodDelay.Value;

        // VFX
        public bool  VFX_Enable => NjordConfig.VFX_Enable.Value;
        public Color VFX_Color => NjordConfig.VFX_Color.Value;

        // Debug
        public bool Debug_Enable => NjordConfig.Debug_Enable.Value;
        public bool Debug_PhysicsWind => NjordConfig.Debug_PhysicsWind.Value;
        public bool Debug_AuthControl => NjordConfig.Debug_AuthControl.Value;

        // Speed limits
        public float MaxSpeed_Raft => NjordConfig.MaxSpeed_Raft.Value;
        public float MaxSpeed_Karve => NjordConfig.MaxSpeed_Karve.Value;
        public float MaxSpeed_Longship => NjordConfig.MaxSpeed_Longship.Value;
        public float MaxSpeed_Drakkar => NjordConfig.MaxSpeed_Drakkar.Value;
        
        // Removed WriteToPackage and ReadFromPackage as ServerSync handles this natively
    }
}
