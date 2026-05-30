using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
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
        PingmeSettingsDialog? settingsDialog;

        const string HotkeyCode = "pingmesettings";

        public override void StartClientSide(ICoreClientAPI api)
        {
            capi = api;

            try
            {
                config = capi.LoadModConfig<PingmeConfig>("pingme.json") ?? new PingmeConfig();
            }
            catch (Exception ex)
            {
                capi.Logger.Warning($"[PingMe] Failed to load pingme.json — using defaults. {ex.Message}");
                config = new PingmeConfig();
            }
            config.Validate();
            // Re-save so the on-disk file picks up any new fields added by this version.
            capi.StoreModConfig(config, "pingme.json");

            toastManager = new ToastManager(capi, config);
            pingme = new PingmeService(capi, toastManager, config);
            itemTracker = new ItemTracker(capi, toastManager, config);

            // Hotkey for the settings dialog. Default: unbound — user can assign in Controls.
            capi.Input.RegisterHotKey(HotkeyCode, "PingMe: settings", GlKeys.P, HotkeyType.GUIOrOtherControls);
            capi.Input.SetHotKeyHandler(HotkeyCode, _ => { ToggleSettings(); return true; });

            // Expose the dialog to the chat command (`.pingme open`).
            pingme.OpenSettings = OpenSettings;

            capi.Event.ChatMessage += pingme.OnChatMessage;
            capi.Event.OnSendChatMessage += pingme.OnSendChatMessage;

            // LevelFinalize fires after world load — give an extra grace period before
            // snapshotting the inventory so all the player slots have been streamed in.
            capi.Event.LevelFinalize += () =>
            {
                capi.Event.RegisterCallback(_ => itemTracker.Start(), 2000);
            };
        }

        void EnsureDialog()
        {
            settingsDialog ??= new PingmeSettingsDialog(capi, config, OnConfigSaved);
        }

        public void OpenSettings()
        {
            EnsureDialog();
            if (settingsDialog != null && !settingsDialog.IsOpened()) settingsDialog.TryOpen();
        }

        public void ToggleSettings()
        {
            EnsureDialog();
            if (settingsDialog == null) return;
            if (settingsDialog.IsOpened()) settingsDialog.TryClose();
            else settingsDialog.TryOpen();
        }

        void OnConfigSaved()
        {
            try { capi.StoreModConfig(config, "pingme.json"); }
            catch (Exception ex) { capi.Logger.Error($"[PingMe] StoreModConfig failed: {ex}"); }
        }

        public override void Dispose()
        {
            if (capi == null) return;

            try { itemTracker?.Stop(); } catch { }

            if (pingme != null)
            {
                capi.Event.ChatMessage -= pingme.OnChatMessage;
                capi.Event.OnSendChatMessage -= pingme.OnSendChatMessage;
            }

            try { settingsDialog?.TryClose(); } catch { }
            try { settingsDialog?.Dispose(); } catch { }

            try { toastManager?.Dispose(); } catch { }

            // Only persist if we managed to load a config at all.
            if (config != null)
            {
                try { capi.StoreModConfig(config, "pingme.json"); } catch { }
            }
        }
    }
}
