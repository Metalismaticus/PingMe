using Vintagestory.API.Client;
using Vintagestory.API.Common;
using System;

namespace PingMe
{
    public class PingMeModSystem : ModSystem
    {
        ICoreClientAPI capi = null!;
        ToastManager toastManager = null!;
        PingmeService pingme = null!;
        ItemTracker itemTracker = null!;
        PingmeConfig config = null!;

        public override void StartClientSide(ICoreClientAPI api)
        {
            capi = api;

            config = capi.LoadModConfig<PingmeConfig>("pingme.json");
            if (config == null)
            {
                config = new PingmeConfig();
            }
            config.Validate();

            toastManager = new ToastManager(capi, config);
            pingme = new PingmeService(capi, toastManager, config);
            itemTracker = new ItemTracker(capi, toastManager, config);

            capi.Event.ChatMessage += pingme.OnChatMessage;
            capi.Event.OnSendChatMessage += pingme.OnSendChatMessage;

            // Use LevelFinalize which fires after everything is loaded
            capi.Event.LevelFinalize += () =>
            {
                // Give extra time for everything to initialize
                capi.Event.RegisterCallback((dt) =>
                {
                    itemTracker.Start();
                }, 2000);
            };
        }

        public override void Dispose()
        {
            if (capi == null) return;

            if (itemTracker != null)
            {
                itemTracker.Stop();
            }

            if (pingme != null)
            {
                capi.Event.ChatMessage -= pingme.OnChatMessage;
                capi.Event.OnSendChatMessage -= pingme.OnSendChatMessage;
            }

            if (toastManager != null)
            {
                toastManager.Dispose();
            }

            capi.StoreModConfig(config, "pingme.json");
        }
    }
}