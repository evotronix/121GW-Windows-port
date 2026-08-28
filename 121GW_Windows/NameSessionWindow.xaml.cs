using System.Windows;

namespace _121GW
{
    public partial class NameSessionWindow : Window
    {
        public string SessionName => NameBox.Text;
        public NameSessionWindow(string initial)
        {
            InitializeComponent();
            NameBox.Text = initial;
            NameBox.SelectAll();
            Loaded += (_, _) => NameBox.Focus();
        }
        private void Save_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
        }
    }
}
