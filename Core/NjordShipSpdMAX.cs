using UnityEngine;

namespace Njord.Core
{
    public static class NjordShipSpeed
    {
        private static string CleanName(Ship ship)
        {
            if (ship == null)
                return "unknown";

            string name = ship.name;
            if (string.IsNullOrEmpty(name))
                name = ship.gameObject.name;

            return name.Replace("(Clone)", "").Trim().ToLowerInvariant();
        }

        /// <summary>
        /// The cap Njord is enforcing on this hull right now, including her refit.
        /// </summary>
        public static float GetMaxSpeedForShip(Ship ship)
        {
            float max = GetBaseMaxSpeedForShip(ship);

            if (max <= 0f)
                return 0f;

            // A refitted hull carries a higher ceiling than her class. Applied here rather
            // than at the limiter so that everything downstream - the clamp, the HUD's
            // speed ratio, and the cap the speed sampler publishes - all agree on one
            // number. Publishing the base cap while sailing to a raised one would make the
            // exported record look like a cheat.
            max *= NjordShipTier.SpeedFactor(ship);

            // A loaded Knarr sits lower and drags more: her cap falls with the weight in the hold.
            max *= NjordKnarr.CargoSpeedFactor(ship);

            if (max <= 0f || float.IsNaN(max) || float.IsInfinity(max))
                return 0f;

            return max;
        }

        /// <summary>
        /// This hull class's configured cap, before any refit. Separate from the above
        /// because the shipwright panel has to quote what a refit does to it in m/s: a
        /// multiplier alone is a claim about speed, and on a server whose caps are set
        /// beyond anything a hull can reach it is a false one.
        /// </summary>
        public static float GetBaseMaxSpeedForShip(Ship ship)
        {
            if (ship == null)
                return 0f;

            string name = CleanName(ship);

            float max = 0f;

            // The Knarr is vanilla's Trailership prefab, finished (NjordKnarr).
            if (name.Contains("trailership"))
                max = NjordConfig.MaxSpeed_Knarr.Value;
            else if (name.Contains("raft"))
                max = NjordConfig.MaxSpeed_Raft.Value;
            else if (name.Contains("karve"))
                max = NjordConfig.MaxSpeed_Karve.Value;
            // The vanilla hulls are named VikingShip and VikingShip_Ashlands; "longship" and
            // "drakkar" are what players call them, not what the prefabs are called. Matching
            // only the spoken names meant neither ever resolved, so both fell through to
            // max = 0 and the limiter — which is gated on max > 0 — never ran on them.
            // Ashlands is tested first because "vikingship" is a substring of it.
            else if (name.Contains("vikingship_ashlands") || name.Contains("drakkar"))
                max = NjordConfig.MaxSpeed_Drakkar.Value;
            else if (name.Contains("vikingship") || name.Contains("longship"))
                max = NjordConfig.MaxSpeed_Longship.Value;

            if (Plugin.OdinShipDetected || Plugin.OdinShipPlusDetected)
            {
                if (name.Contains("mercantship")) max = NjordConfig.MaxSpeed_MercantShip.Value;
                else if (name.Contains("bigcargoship")) max = NjordConfig.MaxSpeed_BigCargoShip.Value;
                else if (name.Contains("cargoship")) max = NjordConfig.MaxSpeed_CargoShip.Value;
                else if (name.Contains("doublerowingcanoe")) max = NjordConfig.MaxSpeed_DoubleRowingCanoe.Value;
                else if (name.Contains("rowingcanoe")) max = NjordConfig.MaxSpeed_RowingCanoe.Value;
                else if (name.Contains("littleboat")) max = NjordConfig.MaxSpeed_LittleBoat.Value;
                else if (name.Contains("warship")) max = NjordConfig.MaxSpeed_WarShip.Value;
            }

            if (Plugin.OdinShipPlusDetected)
            {
                if (name.Contains("cargocaravel")) max = NjordConfig.MaxSpeed_CargoCaravel.Value;
                else if (name.Contains("hugecargoship")) max = NjordConfig.MaxSpeed_HugeCargoShip.Value;
                else if (name.Contains("cargoanimalship")) max = NjordConfig.MaxSpeed_CargoAnimalShip.Value;
                else if (name.Contains("herculeship")) max = NjordConfig.MaxSpeed_HerculeShip.Value;
                else if (name.Contains("fastshipskuldelev")) max = NjordConfig.MaxSpeed_FastShipSkuldelev.Value;
                else if (name.Contains("skuldelev")) max = NjordConfig.MaxSpeed_Skuldelev.Value;
                else if (name.Contains("tauruswarship")) max = NjordConfig.MaxSpeed_TaurusWarShip.Value;
                else if (name.Contains("goblinship")) max = NjordConfig.MaxSpeed_GoblinShip.Value;
            }

            if (max <= 0f || float.IsNaN(max) || float.IsInfinity(max))
                return 0f;

            return max;
        }
    }
}
