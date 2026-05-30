using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace PingMe
{
    /// <summary>
    /// Settings dialog for PingMe. Mirrors every option that is otherwise
    /// configurable through the .pingme chat commands.
    /// </summary>
    public class PingmeSettingsDialog : GuiDialog
    {
        public override string ToggleKeyCombinationCode => "pingmesettings";

        readonly PingmeConfig config;
        readonly Action onSaved;

        public PingmeSettingsDialog(ICoreClientAPI capi, PingmeConfig config, Action onSaved) : base(capi)
        {
            this.config = config;
            this.onSaved = onSaved;
            ComposeDialog();
        }

        void ComposeDialog()
        {
            // Layout constants — with deliberate breathing room.
            const double rowH = 26;
            const double switchW = 36;
            const double switchGap = 14;
            const double dialogW = 560;
            const double rightMargin = 6;
            const double areaW = dialogW;
            const double rowWidth = areaW - rightMargin;
            const double hdrH = 20;
            const double tipH = 16;
            const double hdrToTip = 4;        // gap between section header and its description
            const double tipToArea = 8;       // gap between description and the text area
            const double sectionGap = 14;     // gap between sections
            const double switchRowGap = 8;    // gap between consecutive switch rows

            // Leave breathing room below the title bar so the first switch
            // does not visually touch its bottom border.
            double y = 12;

            // --- Switch rows -----------------------------------------------
            var swSound = ElementBounds.Fixed(0, y + 2, switchW, rowH);
            var lblSound = ElementBounds.Fixed(switchW + switchGap, y + 4, rowWidth - switchW - switchGap, rowH);
            y += rowH + switchRowGap;

            var swSystem = ElementBounds.Fixed(0, y + 2, switchW, rowH);
            var lblSystem = ElementBounds.Fixed(switchW + switchGap, y + 4, rowWidth - switchW - switchGap, rowH);
            y += rowH + switchRowGap;

            var swItems = ElementBounds.Fixed(0, y + 2, switchW, rowH);
            var lblItems = ElementBounds.Fixed(switchW + switchGap, y + 4, rowWidth - switchW - switchGap, rowH);
            y += rowH + 14;

            // --- Duration row ----------------------------------------------
            var lblDuration = ElementBounds.Fixed(0, y + 4, 200, rowH);
            var inpDuration = ElementBounds.Fixed(208, y, 100, rowH);
            y += rowH + 16;

            // --- Section: Nicknames ----------------------------------------
            var hdrNicks = ElementBounds.Fixed(0, y, rowWidth, hdrH);
            y += hdrH + hdrToTip;
            var tipNicks = ElementBounds.Fixed(0, y, rowWidth, tipH);
            y += tipH + tipToArea;
            var areaNicks = ElementBounds.Fixed(0, y, rowWidth, 82);
            y += 82 + sectionGap;

            // --- Section: Pass prefixes ------------------------------------
            var hdrPass = ElementBounds.Fixed(0, y, rowWidth, hdrH);
            y += hdrH + hdrToTip;
            var tipPass = ElementBounds.Fixed(0, y, rowWidth, tipH);
            y += tipH + tipToArea;
            var areaPass = ElementBounds.Fixed(0, y, rowWidth, 56);
            y += 56 + sectionGap;

            // --- Section: Block prefixes -----------------------------------
            var hdrBlock = ElementBounds.Fixed(0, y, rowWidth, hdrH);
            y += hdrH + hdrToTip;
            var tipBlock = ElementBounds.Fixed(0, y, rowWidth, tipH);
            y += tipH + tipToArea;
            var areaBlock = ElementBounds.Fixed(0, y, rowWidth, 56);
            y += 56 + sectionGap;

            // --- Section: Ignored authors ----------------------------------
            var hdrIgnore = ElementBounds.Fixed(0, y, rowWidth, hdrH);
            y += hdrH + hdrToTip;
            var tipIgnore = ElementBounds.Fixed(0, y, rowWidth, tipH);
            y += tipH + tipToArea;
            var areaIgnore = ElementBounds.Fixed(0, y, rowWidth, 56);
            y += 56 + sectionGap + 6;

            // --- Buttons (right-aligned with explicit right margin) --------
            const double btnSaveW = 140;
            const double btnCancelW = 110;
            const double btnGap = 8;
            var btnSave = ElementBounds.Fixed(rowWidth - btnSaveW, y, btnSaveW, 30);
            var btnCancel = ElementBounds.Fixed(rowWidth - btnSaveW - btnGap - btnCancelW, y, btnCancelW, 30);
            y += 32;

            // Background and outer dialog
            var bgBounds = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            bgBounds.BothSizing = ElementSizing.FitToChildren;
            bgBounds.WithChildren(
                lblSound, swSound,
                lblSystem, swSystem,
                lblItems, swItems,
                lblDuration, inpDuration,
                hdrNicks, tipNicks, areaNicks,
                hdrPass, tipPass, areaPass,
                hdrBlock, tipBlock, areaBlock,
                hdrIgnore, tipIgnore, areaIgnore,
                btnCancel, btnSave);

            var dialogBounds = ElementStdBounds.AutosizedMainDialog
                .WithAlignment(EnumDialogArea.CenterMiddle);

            var hdrFont = CairoFont.WhiteSmallishText();
            hdrFont.UnscaledFontsize = 17;
            hdrFont.WithWeight(Cairo.FontWeight.Bold);

            var tipFont = CairoFont.WhiteDetailText();
            tipFont.UnscaledFontsize = 13;

            string nicksText  = string.Join("\n", config.Nicknames.OrderBy(s => s));
            string passText   = string.Join("\n", config.SystemPassPrefixes);
            string blockText  = string.Join("\n", config.SystemBlockPrefixes);
            string ignoreText = string.Join("\n", config.IgnoredAuthors.OrderBy(s => s));

            SingleComposer = capi.Gui
                .CreateCompo("pingme-settings", dialogBounds)
                .AddShadedDialogBG(bgBounds, true)
                .AddDialogTitleBar("PingMe Settings", () => TryClose())
                .BeginChildElements(bgBounds)

                    .AddStaticText("Sound on mention",     CairoFont.WhiteSmallishText(), lblSound)
                    .AddSwitch(b => config.SoundEnabled = b,         swSound,  "swSound")

                    .AddStaticText("System notifications", CairoFont.WhiteSmallishText(), lblSystem)
                    .AddSwitch(b => config.SystemNotifications = b,  swSystem, "swSystem")

                    .AddStaticText("Item pickup toasts",   CairoFont.WhiteSmallishText(), lblItems)
                    .AddSwitch(b => config.ItemNotifications = b,    swItems,  "swItems")

                    .AddStaticText("Toast duration (sec):", CairoFont.WhiteSmallishText(), lblDuration)
                    .AddNumberInput(inpDuration, OnDurationChanged, CairoFont.WhiteSmallishText(), "inpDuration")

                    // ---- Nicknames ----
                    .AddStaticText("Nicknames", hdrFont, hdrNicks)
                    .AddStaticText("Words/names that trigger a chat ping. One per line.", tipFont, tipNicks)
                    .AddTextArea(areaNicks,  null, CairoFont.WhiteSmallText(), "txtNicks")

                    // ---- Pass prefixes ----
                    .AddStaticText("Pass prefixes — whitelist (system messages only)", hdrFont, hdrPass)
                    .AddStaticText("Start-of-text match. Always show, even if 'System notifications' is off.", tipFont, tipPass)
                    .AddTextArea(areaPass,   null, CairoFont.WhiteSmallText(), "txtPass")

                    // ---- Block prefixes ----
                    .AddStaticText("Block prefixes — blacklist (system messages only)", hdrFont, hdrBlock)
                    .AddStaticText("Start-of-text match. Never show, even if 'System notifications' is on.", tipFont, tipBlock)
                    .AddTextArea(areaBlock,  null, CairoFont.WhiteSmallText(), "txtBlock")

                    // ---- Ignored authors ----
                    .AddStaticText("Ignored authors (chat messages)", hdrFont, hdrIgnore)
                    .AddStaticText("Chat from these player names will not trigger a mention ping. One name per line.", tipFont, tipIgnore)
                    .AddTextArea(areaIgnore, null, CairoFont.WhiteSmallText(), "txtIgnore")

                    .AddSmallButton("Cancel", () => { TryClose(); return true; }, btnCancel)
                    .AddSmallButton("Save & Close", OnSaveClicked, btnSave, EnumButtonStyle.Normal)

                .EndChildElements()
                .Compose();

            // Seed widget values from config
            SingleComposer.GetSwitch("swSound").SetValue(config.SoundEnabled);
            SingleComposer.GetSwitch("swSystem").SetValue(config.SystemNotifications);
            SingleComposer.GetSwitch("swItems").SetValue(config.ItemNotifications);
            SingleComposer.GetNumberInput("inpDuration").SetValue(config.ToastStaySeconds.ToString("0.##", CultureInfo.InvariantCulture));
            SingleComposer.GetTextArea("txtNicks").SetValue(nicksText);
            SingleComposer.GetTextArea("txtPass").SetValue(passText);
            SingleComposer.GetTextArea("txtBlock").SetValue(blockText);
            SingleComposer.GetTextArea("txtIgnore").SetValue(ignoreText);
        }

        void OnDurationChanged(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return;
            if (float.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float v))
            {
                config.ToastStaySeconds = Math.Max(0.5f, Math.Min(30f, v));
            }
        }

        bool OnSaveClicked()
        {
            // Re-read text areas in case last change hadn't flushed.
            var nicks  = SingleComposer.GetTextArea("txtNicks").GetText() ?? string.Empty;
            var pass   = SingleComposer.GetTextArea("txtPass").GetText() ?? string.Empty;
            var block  = SingleComposer.GetTextArea("txtBlock").GetText() ?? string.Empty;
            var ignore = SingleComposer.GetTextArea("txtIgnore").GetText() ?? string.Empty;

            config.Nicknames           = new HashSet<string>(SplitLines(nicks),  StringComparer.OrdinalIgnoreCase);
            config.IgnoredAuthors      = new HashSet<string>(SplitLines(ignore), StringComparer.OrdinalIgnoreCase);
            config.SystemPassPrefixes  = SplitLines(pass).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            config.SystemBlockPrefixes = SplitLines(block).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            // Force re-read of duration in case the user typed and didn't blur.
            OnDurationChanged(SingleComposer.GetNumberInput("inpDuration").GetText());

            config.Validate();
            onSaved?.Invoke();

            capi.ShowChatMessage("[pingme] Settings saved.");
            TryClose();
            return true;
        }

        static IEnumerable<string> SplitLines(string s)
        {
            if (string.IsNullOrEmpty(s)) yield break;
            foreach (var raw in s.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n'))
            {
                var t = raw.Trim();
                if (t.Length > 0) yield return t;
            }
        }

        public override bool TryOpen()
        {
            // Always rebuild on open so values mirror the current config (e.g. after
            // somebody toggled them via chat commands while the dialog was closed).
            ComposeDialog();
            return base.TryOpen();
        }
    }
}
