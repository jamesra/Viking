using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Duende.IdentityModel.Client;
using Viking.Tokens;

namespace Viking.UI.WPF.Forms
{
    /// <summary>
    /// Asks the user to sign in again before (or after) their sign-in expires, when Viking has no password to renew it
    /// with (a session opened from a launch link). Viking keeps running behind it and nothing unsaved is lost: a save made
    /// while signed out is refused and can be made again after signing in.
    /// </summary>
    public sealed class SignInAgainWindow : Window
    {
        private readonly Func<string, string, CancellationToken, Task<TokenResponse>> signIn;
        private readonly TextBox userBox;
        private readonly PasswordBox passwordBox;
        private readonly TextBlock status;
        private readonly Button signInButton;

        /// <summary>The token from a successful sign-in; null when the user chose Later.</summary>
        public TokenResponse Token { get; private set; }

        /// <summary>The user name and password that signed in, for later automatic renewals.</summary>
        public (string User, string Password) SignedInAs { get; private set; }

        /// <param name="signIn">Requests a volume token for a user name and password (<c>LoginWindow.SignInAgain</c>).</param>
        /// <param name="userName">The signed-in user, read from the current token; editable.</param>
        /// <param name="expiresAtUtc">When the current sign-in expires.</param>
        public SignInAgainWindow(Func<string, string, CancellationToken, Task<TokenResponse>> signIn, string userName, DateTime expiresAtUtc)
        {
            this.signIn = signIn ?? throw new ArgumentNullException(nameof(signIn));
            Title = "Viking: sign in again";
            SizeToContent = SizeToContent.WidthAndHeight;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Topmost = true;

            StackPanel panel = new() { Margin = new Thickness(16), Width = 380 };
            panel.Children.Add(new TextBlock { Text = Message(expiresAtUtc, DateTime.UtcNow), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });

            panel.Children.Add(new Label { Content = "_User name", Padding = new Thickness(0, 0, 0, 2) });
            userBox = new TextBox { Text = userName ?? "", Margin = new Thickness(0, 0, 0, 8) };
            panel.Children.Add(userBox);

            panel.Children.Add(new Label { Content = "_Password", Padding = new Thickness(0, 0, 0, 2) });
            passwordBox = new PasswordBox { Margin = new Thickness(0, 0, 0, 8) };
            panel.Children.Add(passwordBox);

            status = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = System.Windows.Media.Brushes.DarkRed, Margin = new Thickness(0, 0, 0, 8) };
            panel.Children.Add(status);

            StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            signInButton = new Button { Content = "_Sign in", IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0) };
            signInButton.Click += async (_, _) => await SignInAsync();
            Button later = new() { Content = "_Later", IsCancel = true, MinWidth = 80 };
            buttons.Children.Add(signInButton);
            buttons.Children.Add(later);
            panel.Children.Add(buttons);

            Content = panel;
            Loaded += (_, _) => (string.IsNullOrWhiteSpace(userBox.Text) ? (UIElement)userBox : passwordBox).Focus();
        }

        /// <summary>The window's explanation: before or after expiry, and that work is kept.</summary>
        public static string Message(DateTime expiresAtUtc, DateTime nowUtc)
        {
            TimeSpan left = expiresAtUtc - nowUtc;
            string when = left <= TimeSpan.Zero
                ? "Your sign-in has expired, so Viking cannot load or save annotations until you sign in again."
                : $"Your sign-in expires in {Math.Max(1, (int)Math.Ceiling(left.TotalMinutes))} minutes.";
            return when + " Enter your password to stay signed in. Viking stays open and your work is kept.";
        }

        private async Task SignInAsync()
        {
            string user = userBox.Text.Trim();
            string password = passwordBox.Password;
            if (user.Length == 0 || password.Length == 0)
            {
                status.Text = "Enter your user name and password.";
                return;
            }

            signInButton.IsEnabled = false;
            Cursor = Cursors.Wait;
            status.Text = "Signing in...";
            try
            {
                TokenResponse token = await signIn(user, password, CancellationToken.None);
                if (token is null || token.IsError || string.IsNullOrEmpty(token.AccessToken))
                {
                    status.Text = "Sign-in failed: " + TokenErrorHelper.ToUserMessage(token);
                    return;
                }

                Token = token;
                SignedInAs = (user, password);
                DialogResult = true;
            }
            catch (Exception ex)
            {
                status.Text = "Sign-in failed: " + TokenErrorHelper.ToExceptionMessage(ex);
            }
            finally
            {
                signInButton.IsEnabled = true;
                Cursor = null;
            }
        }
    }
}
