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

        public static float GetMaxSpeedForShip(Ship ship)
        {
            if (ship == null)
                return 0f;

            string name = CleanName(ship);

            float max = 0f;

            if (name.Contains("raft"))
                max = NjordConfig.MaxSpeed_Raft.Value;
            else if (name.Contains("karve"))
                max = NjordConfig.MaxSpeed_Karve.Value;
            else if (name.Contains("longship"))
                max = NjordConfig.MaxSpeed_Longship.Value;
            else if (name.Contains("drakkar"))
                max = NjordConfig.MaxSpeed_Drakkar.Value;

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
