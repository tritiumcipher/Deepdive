using System.Windows;

namespace DesktopAgent.App;

public partial class ReviewWindow : Window
{
    public ReviewWindow(string message)
    {
        InitializeComponent();
        MessageText.Text = message;
        Left = SystemParameters.WorkArea.Left + (SystemParameters.WorkArea.Width - Width) / 2;
        Top = SystemParameters.WorkArea.Top + 78;
    }

    private void Allow_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void Deny_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
