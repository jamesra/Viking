using System;
using System.Drawing;
using System.Windows.Forms;

namespace Viking.UI.Controls
{
    public partial class SectionViewerControl
    {
        private Panel? _noticeBanner;
        private Label? _noticeBannerText;
        private Action? _noticeBannerRetry;
        private Func<string>? _noticeBannerDetails;

        /// <summary>
        /// Shows a non-modal banner above the viewer with Retry, Details and Dismiss, until <see cref="HideNoticeBanner"/> or
        /// Dismiss. Used for annotation saves the server did not confirm (decision record 0015), so a failing network does not
        /// stop the user with a box per edit. Showing it again replaces the text and actions. Call from any thread; UI work is
        /// marshaled.
        /// </summary>
        /// <param name="message">One line for the banner.</param>
        /// <param name="retry">Run by Retry.</param>
        /// <param name="details">Read when Details is pressed, so it can return the latest cause; shown in a copyable box.</param>
        public void ShowNoticeBanner(string message, Action retry, Func<string> details)
        {
            if (IsDisposed)
                return;

            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke(new Action(() => ShowNoticeBanner(message, retry, details)));
                }
                catch (ObjectDisposedException)
                {
                }

                return;
            }

            EnsureNoticeBanner();
            _noticeBannerText!.Text = message;
            _noticeBannerRetry = retry;
            _noticeBannerDetails = details;
            _noticeBanner!.Visible = true;
        }

        /// <summary>Hides the banner <see cref="ShowNoticeBanner"/> shows, if it is up. Call from any thread.</summary>
        public void HideNoticeBanner()
        {
            if (IsDisposed || _noticeBanner is null)
                return;

            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke(new Action(HideNoticeBanner));
                }
                catch (ObjectDisposedException)
                {
                }

                return;
            }

            _noticeBanner.Visible = false;
        }

        private void EnsureNoticeBanner()
        {
            if (_noticeBanner is not null)
                return;

            _noticeBannerText = new Label { AutoSize = true, Margin = new Padding(6, 7, 12, 0) };
            Button retry = new() { Text = "Retry", AutoSize = true };
            retry.Click += (_, _) => _noticeBannerRetry?.Invoke();
            Button details = new() { Text = "Details", AutoSize = true };
            details.Click += (_, _) => ShowCopyableDetails("Change not saved", _noticeBannerDetails?.Invoke() ?? string.Empty);
            Button dismiss = new() { Text = "Dismiss", AutoSize = true };
            dismiss.Click += (_, _) => _noticeBanner!.Visible = false;

            FlowLayoutPanel row = new() { Dock = DockStyle.Fill, WrapContents = false };
            row.Controls.AddRange([_noticeBannerText, retry, details, dismiss]);
            _noticeBanner = new Panel
            {
                Name = "noticeBanner",
                Dock = DockStyle.Top,
                Height = 34,
                BackColor = Color.FromArgb(255, 236, 179),
                Visible = false
            };
            _noticeBanner.Controls.Add(row);

            // Host it on the form, as the viewer tool strip is: DirectX Present on this control would cover a child. Just
            // above this control in the form's z-order, so it docks after the menu and tool strip and sits right above the view.
            Control? host = Parent;
            if (host is null)
            {
                Controls.Add(_noticeBanner);
                return;
            }

            host.Controls.Add(_noticeBanner);
            host.Controls.SetChildIndex(_noticeBanner, host.Controls.GetChildIndex(this) + 1);
            Disposed += (_, _) => _noticeBanner?.Dispose();
        }

        /// <summary>A modal box with read-only, copyable text and Copy and Close buttons, owned by the viewer's form.</summary>
        private void ShowCopyableDetails(string title, string details)
        {
            using var dialog = new Form
            {
                Text = title,
                StartPosition = FormStartPosition.CenterParent,
                ClientSize = new Size(640, 260),
                MinimizeBox = false,
                MaximizeBox = false,
                ShowIcon = false,
                ShowInTaskbar = false,
                FormBorderStyle = FormBorderStyle.FixedDialog
            };
            var box = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Dock = DockStyle.Fill,
                Text = details.Replace("\r\n", "\n").Replace("\n", "\r\n")
            };
            var copy = new Button { Text = "Copy", DialogResult = DialogResult.None, Width = 80 };
            copy.Click += (_, _) =>
            {
                if (box.Text.Length > 0)
                    Clipboard.SetText(box.Text);
            };
            var close = new Button { Text = "Close", DialogResult = DialogResult.OK, Width = 80 };
            var buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                FlowDirection = FlowDirection.RightToLeft,
                Height = 36,
                Padding = new Padding(6)
            };
            buttons.Controls.Add(close);
            buttons.Controls.Add(copy);
            dialog.Controls.Add(box);
            dialog.Controls.Add(buttons);
            dialog.AcceptButton = close;
            dialog.CancelButton = close;
            dialog.ShowDialog(FindForm());
        }
    }
}
