using System;
using System.Drawing;
using System.Windows.Forms;

namespace Viking.UI.Controls
{
    /// <summary>
    /// The notice banner <see cref="SectionViewerControl.ShowNoticeBanner"/> shows: a message that wraps, with Retry, Details
    /// and Dismiss docked at the right. The buttons are never clipped; at a narrow width the message wraps and the banner
    /// grows taller instead.
    /// </summary>
    internal sealed class NoticeBannerPanel : Panel
    {
        /// <summary>Banner height when the message fits on one line.</summary>
        internal const int MinimumHeight = 34;

        /// <summary>Narrowest the message is measured at, so a tiny banner grows to a sane height rather than one line per word.</summary>
        private const int MinimumTextWidth = 100;

        private readonly Label _text;
        private readonly FlowLayoutPanel _buttons;

        /// <summary>Creates the hidden banner. Dismiss hides it; <paramref name="retry"/> and <paramref name="details"/> run on their buttons.</summary>
        internal NoticeBannerPanel(Action retry, Action details)
        {
            Name = "noticeBanner";
            Dock = DockStyle.Top;
            Height = MinimumHeight;
            BackColor = Color.FromArgb(255, 236, 179);
            Visible = false;

            _text = new Label { Name = "noticeBannerText", AutoSize = false, Dock = DockStyle.Fill, Padding = new Padding(6, 9, 12, 0) };
            Button retryButton = new() { Name = "noticeBannerRetry", Text = "Retry", AutoSize = true };
            retryButton.Click += (_, _) => retry();
            Button detailsButton = new() { Name = "noticeBannerDetails", Text = "Details", AutoSize = true };
            detailsButton.Click += (_, _) => details();
            Button dismissButton = new() { Name = "noticeBannerDismiss", Text = "Dismiss", AutoSize = true };
            dismissButton.Click += (_, _) => Visible = false;

            _buttons = new FlowLayoutPanel
            {
                AutoSize = true,
                Dock = DockStyle.Right,
                WrapContents = false,
                Padding = new Padding(0, 3, 0, 0)
            };
            _buttons.Controls.AddRange([retryButton, detailsButton, dismissButton]);

            // Fill goes first in z-order so the buttons dock before it and the text takes the remaining width.
            Controls.Add(_text);
            Controls.Add(_buttons);
        }

        /// <summary>The message label.</summary>
        internal Label MessageLabel => _text;

        /// <summary>The panel holding the three buttons.</summary>
        internal Control ButtonPanel => _buttons;

        /// <summary>Replaces the message and resizes the banner to fit it.</summary>
        internal void SetMessage(string message)
        {
            _text.Text = message;
            FitHeight();
        }

        protected override void OnResize(EventArgs eventargs)
        {
            base.OnResize(eventargs);
            FitHeight();
        }

        /// <summary>Sets the height so the wrapped message and the buttons both fit, never below <see cref="MinimumHeight"/>.</summary>
        private void FitHeight()
        {
            // Resize fires from the base constructor, before the children exist.
            if (_buttons is null || _text is null)
                return;

            int textWidth = ClientSize.Width - _buttons.PreferredSize.Width - _text.Padding.Horizontal;
            textWidth = Math.Max(textWidth, MinimumTextWidth);

            Size measured = TextRenderer.MeasureText(_text.Text, _text.Font, new Size(textWidth, int.MaxValue), TextFormatFlags.WordBreak);
            int height = Math.Max(MinimumHeight, Math.Max(measured.Height + _text.Padding.Vertical + 6, _buttons.PreferredSize.Height));
            if (Height != height)
                Height = height;
        }
    }
}
