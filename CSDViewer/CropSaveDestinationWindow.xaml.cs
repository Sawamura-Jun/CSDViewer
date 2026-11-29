using System.Windows;

namespace CSDViewer;

public partial class CropSaveDestinationWindow : Window
{
    internal CropSaveDestinationWindow(MainWindow owner, string destination)
    {
        InitializeComponent();
        Owner = owner;
        CropSavePathTextBox.Text = destination;
        CropSavePathTextBox.SelectAll();
    }

    internal string Destination => CropSavePathTextBox.Text;

    private void ConfirmDestinationButton_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
