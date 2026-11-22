namespace Njord
{
    public static class NjordDebug
    {
        private static bool _startupPrinted = false;

        private static bool IsEnabled()
        {
            try
            {
                // NjordConfig may not be bound very early in startup; guard against null
                return Njord.Core.NjordConfig.Debug_Enable != null && Njord.Core.NjordConfig.Debug_Enable.Value;
            }
            catch
            {
                return false;
            }
        }

        // ─────────────────────────────────────────────────────────────
        // STARTUP LOG (ONCE)
        // ─────────────────────────────────────────────────────────────
        public static void Startup()
        {
            if (_startupPrinted)
                return;

            _startupPrinted = true;

            // Null-safe guard (rare but prevents early-load NRE)
            if (Plugin.Log != null)
                Plugin.Log.LogInfo("⚓ [Njord] The longship wakes. The sea remembers your hand.");
        }

        // ─────────────────────────────────────────────────────────────
        // INFO
        // ─────────────────────────────────────────────────────────────
        public static void Info(string msg)
        {
            if (!IsEnabled())
                return;

            Plugin.Log?.LogInfo("[Njord] " + msg);
        }

        // ─────────────────────────────────────────────────────────────
        // DEBUG
        // Emitted at Info level on purpose: BepInEx's default disk log level is
        // "Fatal, Error, Warning, Message, Info", so anything written with LogDebug never
        // reaches LogOutput.log and Debug_Enable appears to do nothing. The gate is the
        // config flag, not the BepInEx level.
        // ─────────────────────────────────────────────────────────────
        public static void Debug(string msg)
        {
            if (!IsEnabled())
                return;

            Plugin.Log?.LogInfo("[Njord] " + msg);
        }

        // ─────────────────────────────────────────────────────────────
        // AUTH — ship ownership / control tracing, behind Debug_AuthControl as well
        // ─────────────────────────────────────────────────────────────
        public static void Auth(string msg)
        {
            if (!IsEnabled())
                return;

            try
            {
                if (Njord.Core.NjordConfig.Debug_AuthControl == null || !Njord.Core.NjordConfig.Debug_AuthControl.Value)
                    return;
            }
            catch
            {
                return;
            }

            Plugin.Log?.LogInfo("[Njord] " + msg);
        }

        // ─────────────────────────────────────────────────────────────
        // WARN
        // ─────────────────────────────────────────────────────────────
        public static void Warn(string msg)
        {
            if (!IsEnabled())
                return;

            Plugin.Log?.LogWarning("[Njord] " + msg);
        }

        // ─────────────────────────────────────────────────────────────
        // LOG (always prints — use for important lifecycle events)
        // ─────────────────────────────────────────────────────────────
        public static void Log(string msg)
        {
            Plugin.Log?.LogInfo("[Njord] " + msg);
        }

        // ─────────────────────────────────────────────────────────────
        // ERROR (always prints)
        // ─────────────────────────────────────────────────────────────
        public static void Error(string msg)
        {
            Plugin.Log?.LogError("[Njord] " + msg);
        }
    }
}
