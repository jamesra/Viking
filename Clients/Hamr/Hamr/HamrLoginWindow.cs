using System.Windows;
using Viking.UI.WPF.Controls;
using Viking.UI.WPF.ViewModels;

namespace Hamr
{
    /// <summary>
    /// Identity sign-in, with Viking's login control: a user name and password, or Anonymous.  ShowDialog returns true
    /// once Identity accepted either; <see cref="Login"/> then holds the token.
    /// </summary>
    internal sealed class HamrLoginWindow : Window
    {
        public LoginViewModel Login { get; } = new();

        public HamrLoginWindow(Window owner)
        {
            Title = $"{Program.AppTitle}: sign in";
            Owner = owner;
            //Sizes chosen by eye.
            Width = 500;
            Height = 480;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Content = new LoginControl { DataContext = Login };
            Login.LoginSuccess += (_, _) => DialogResult = true;
        }
    }
}
