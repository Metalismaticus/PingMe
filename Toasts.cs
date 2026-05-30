using Vintagestory.API.Client;
using Vintagestory.API.Common;
using System;
using System.Collections.Generic;

namespace PingMe
{
    public class ToastManager
    {
        readonly ICoreClientAPI capi;
        readonly PingmeConfig config;

        // Each queued toast carries a "playSound" hint so chat/system toasts beep but
        // item-pickup toasts stay silent regardless of how many tail-recursive spawns occur.
        readonly Queue<QueuedToast> queue = new();
        readonly List<ToastHud> active = new();
        const int MaxActive = 3;

        public const float GapY = 10f;
        public const float PanelH = 96f;
        public const float MarginY = 20f;

        double lastSoundAtMs = -999999;

        readonly struct QueuedToast
        {
            public readonly string Title;
            public readonly string Desc;
            public readonly string Author;
            public readonly bool IsChat;
            public readonly bool PlaySound;
            public QueuedToast(string title, string desc, string author, bool isChat, bool playSound)
            {
                Title = title; Desc = desc; Author = author; IsChat = isChat; PlaySound = playSound;
            }
        }

        public ToastManager(ICoreClientAPI capi, PingmeConfig config)
        {
            this.capi = capi ?? throw new ArgumentNullException(nameof(capi));
            this.config = config ?? throw new ArgumentNullException(nameof(config));
        }

        public void Enqueue(string title, string desc)
        {
            queue.Enqueue(new QueuedToast(title, desc, string.Empty, isChat: false, playSound: true));
            TrySpawn();
        }

        public void EnqueueItemNotification(string title, string desc)
        {
            queue.Enqueue(new QueuedToast(title, desc, string.Empty, isChat: false, playSound: false));
            TrySpawn();
        }

        public void EnqueueChat(string title, string author, string body)
        {
            queue.Enqueue(new QueuedToast(title, body ?? "", author, isChat: true, playSound: true));
            TrySpawn();
        }

        void Reflow()
        {
            for (int i = 0; i < active.Count; i++)
            {
                float y = MarginY + i * (PanelH + GapY);
                active[i].SetBaseY(y);
            }
        }

        void TrySpawn()
        {
            while (active.Count < MaxActive && queue.Count > 0)
            {
                var item = queue.Dequeue();

                // Shift existing toasts down by one slot.
                for (int i = 0; i < active.Count; i++)
                {
                    float y = MarginY + (i + 1) * (PanelH + GapY);
                    active[i].SetBaseY(y);
                }

                float myY = MarginY;
                float stayMs = (config?.ToastStaySeconds > 0 ? config.ToastStaySeconds : 3.8f) * 1000f;

                var hud = new ToastHud(capi, item.Title, item.Desc, myY, item.Author, item.IsChat, stayMs);
                hud.ClosedCallback = () =>
                {
                    active.Remove(hud);
                    Reflow();
                    TrySpawn();
                };

                active.Insert(0, hud);
                hud.TryOpen();

                if (item.PlaySound && config?.SoundEnabled == true) TryPlayNotifySound();
            }
        }

        void TryPlayNotifySound()
        {
            double now = capi.InWorldEllapsedMilliseconds;
            if (now - lastSoundAtMs < 150) return;
            lastSoundAtMs = now;

            bool played =
                PlayOnce(new AssetLocation("pingme", "sounds/ui/bells")) ||
                PlayOnce(new AssetLocation("game", "sounds/notify2"));

            if (!played)
                capi.Logger.Debug("[PingMe] Notification sound not played (asset not found/not ready)");
        }

        bool PlayOnce(AssetLocation loc)
        {
            try
            {
                var s = capi.World.LoadSound(new SoundParams
                {
                    Location = loc,
                    ShouldLoop = false,
                    RelativePosition = true,
                    Volume = 1f
                });
                if (s == null) return false;

                s.PlaybackPosition = 0f;
                s.Start();

                int ms = (int)Math.Max(300, s.SoundLengthSeconds * 1000f + 150f);
                capi.Event.RegisterCallback(dt =>
                {
                    try
                    {
                        if (s != null && !s.IsDisposed)
                        {
                            if (s.IsPlaying) s.Stop();
                            s.Dispose();
                        }
                    }
                    catch { /* no-op */ }
                }, ms);

                return true;
            }
            catch
            {
                return false;
            }
        }

        public void Dispose()
        {
            foreach (var toast in active.ToArray())
            {
                try { toast.TryClose(); }
                catch { /* no-op */ }
            }
            active.Clear();
            queue.Clear();
        }
    }

    public class ToastHud : HudElement
    {
        const float EnterMs = 250f, ExitMs = 300f;

        const float MarginX = 20f;
        const float PanelW = 420f;
        const float PanelH = ToastManager.PanelH;

        readonly float stayMs;

        double t0;
        ElementBounds root;

        float baseY;
        float startY;
        float enterTargetY;
        bool isAnimating;
        public Action? ClosedCallback;

        public ToastHud(ICoreClientAPI capi, string title, string desc, float baseY, string author, bool isChat, float stayMs)
            : base(capi)
        {
            this.baseY = baseY;
            this.startY = baseY - 10f;
            this.enterTargetY = baseY;
            this.stayMs = stayMs <= 0 ? 3800f : stayMs;
            this.isAnimating = true;

            string uid = Guid.NewGuid().ToString("N");

            root = ElementBounds.Fixed(0, 0, PanelW, PanelH)
                .WithAlignment(EnumDialogArea.LeftTop)
                .WithFixedAlignmentOffset(MarginX, startY);

            var titleFont = CairoFont.WhiteSmallText(); titleFont.UnscaledFontsize = 22;
            var descFont = CairoFont.WhiteSmallText(); descFont.UnscaledFontsize = 18;
            var authorFont = CairoFont.WhiteSmallText(); authorFont.UnscaledFontsize = 18;
            authorFont.Color = new double[] { 1.0, 0.25, 0.25, 1.0 };

            var tExt = titleFont.GetTextExtents(title ?? "");
            float tW = (float)tExt.Width;
            float tH = (float)tExt.Height;
            float titleX = (PanelW - tW) / 2f;
            float titleY = 10f;
            var tbTitle = ElementBounds.Fixed(titleX, titleY, tW + 2f, tH + 2f);

            double savedRadius = GuiStyle.DialogBGRadius;
            GuiStyle.DialogBGRadius = 8;
            var comp = capi.Gui.CreateCompo("project1-toast-" + uid, root)
                .AddDialogBG(ElementBounds.Fill, false, 0.95f)
                .AddStaticText(title ?? "", titleFont, tbTitle);

            float curY = titleY + tH + 10f;

            if (isChat && !string.IsNullOrEmpty(author))
            {
                var aExt = authorFont.GetTextExtents(author);
                float aW = (float)aExt.Width;
                float aH = (float)aExt.Height;

                var tbAuthor = ElementBounds.Fixed(16f, curY, aW + 2f, aH + 2f);
                comp.AddStaticText(author, authorFont, tbAuthor);

                float bodyX = 16f + aW + 8f;
                float bodyW = PanelW - bodyX - 16f;
                string bodyClamped = TwoLines(descFont, desc ?? string.Empty, bodyW);
                var tbBody = ElementBounds.Fixed(bodyX, curY, bodyW, PanelH - curY - 10f);
                if (!string.IsNullOrEmpty(bodyClamped))
                    comp.AddStaticText(bodyClamped, descFont, tbBody);
            }
            else
            {
                float descW = PanelW - 32f;
                string? descClamped = string.IsNullOrEmpty(desc) ? null : TwoLines(descFont, desc, descW);
                var tbDesc = ElementBounds.Fixed(16f, curY, descW, PanelH - curY - 10f);
                if (!string.IsNullOrEmpty(descClamped))
                    comp.AddStaticText(descClamped, descFont, tbDesc);
            }

            SingleComposer = comp.Compose();
            GuiStyle.DialogBGRadius = savedRadius;
            t0 = capi.InWorldEllapsedMilliseconds;
        }

        static string TwoLines(CairoFont font, string text, float maxWidth)
        {
            if (string.IsNullOrWhiteSpace(text)) return text;

            text = text.Replace("\r\n", " ").Replace("\n", " ").Replace("\r", " ").Replace("\t", " ");
            while (text.Contains("  ")) text = text.Replace("  ", " ");

            string[] words = text.Split(' ');
            string line1 = "", line2 = "";
            bool line1Complete = false;

            foreach (var w in words)
            {
                if (string.IsNullOrEmpty(w)) continue;

                if (!line1Complete)
                {
                    string candidate = string.IsNullOrEmpty(line1) ? w : (line1 + " " + w);

                    double wWidth = font.GetTextExtents(w).Width;
                    if (string.IsNullOrEmpty(line1) && wWidth > maxWidth)
                    {
                        // Single word too wide for line1 — truncate it.
                        string truncated = w;
                        while (truncated.Length > 0)
                        {
                            double testWidth = font.GetTextExtents(truncated + "…").Width;
                            if (testWidth <= maxWidth) break;
                            truncated = truncated.Substring(0, truncated.Length - 1);
                        }
                        line1 = truncated + "…";
                        line1Complete = true;
                        continue;
                    }

                    double candWidth = font.GetTextExtents(candidate).Width;
                    if (candWidth <= maxWidth)
                    {
                        line1 = candidate;
                    }
                    else
                    {
                        line1Complete = true;
                        line2 = w;
                    }
                }
                else
                {
                    string candidate = string.IsNullOrEmpty(line2) ? w : (line2 + " " + w);

                    double candWidth = font.GetTextExtents(candidate).Width;
                    if (candWidth <= maxWidth)
                    {
                        line2 = candidate;
                    }
                    else
                    {
                        string remaining = w;
                        while (remaining.Length > 0)
                        {
                            double testWidth = font.GetTextExtents(line2 + " " + remaining + "…").Width;
                            if (testWidth <= maxWidth) break;
                            remaining = remaining.Substring(0, remaining.Length - 1);
                        }
                        if (remaining.Length > 0)
                        {
                            line2 = line2 + " " + remaining + "…";
                        }
                        else
                        {
                            line2 = line2 + "…";
                        }
                        break;
                    }
                }
            }

            return string.IsNullOrEmpty(line2) ? line1 : (line1 + "\n" + line2);
        }

        float EaseOut(float x) => 1f - (float)Math.Pow(1 - x, 3);

        public override void OnRenderGUI(float dt)
        {
            base.OnRenderGUI(dt);
            double t = capi.InWorldEllapsedMilliseconds - t0;

            if (t <= EnterMs)
            {
                float k = EaseOut((float)(t / EnterMs));
                root.fixedY = startY + (enterTargetY - startY) * k;
                root.CalcWorldBounds();
                return;
            }

            if (t <= EnterMs + stayMs)
            {
                if (isAnimating)
                {
                    root.fixedY = baseY;
                    root.CalcWorldBounds();
                    isAnimating = false;
                }
                return;
            }

            if (t <= EnterMs + stayMs + ExitMs)
            {
                float k = (float)((t - EnterMs - stayMs) / ExitMs);
                root.fixedX = MarginX - 500f * k;
                root.CalcWorldBounds();
                return;
            }

            ClosedCallback?.Invoke();
            TryClose();
        }

        public void SetBaseY(float newBaseY)
        {
            baseY = newBaseY;

            double t = capi.InWorldEllapsedMilliseconds - t0;

            if (t > EnterMs && root != null)
            {
                enterTargetY = newBaseY;
                root.fixedY = baseY;
                root.CalcWorldBounds();
            }
            else
            {
                enterTargetY = newBaseY;
            }
        }

        public override bool ShouldReceiveMouseEvents() => false;
    }
}
