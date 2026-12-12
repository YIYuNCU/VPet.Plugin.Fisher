using System.Windows;

namespace VPet.Plugin.Fisher
{
    public partial class winSetting : Window
    {
        private readonly FisherPlugin plugin;
        public winSetting(FisherPlugin p)
        {
            plugin = p;
            InitializeComponent();
            Resources = Application.Current.Resources;   // 继承宿主全局主题
            CbEnabled.IsChecked = plugin.Set.Enabled;
            CbEnabled.Checked += CbEnabled_Changed;
            CbEnabled.Unchecked += CbEnabled_Changed;
        }

        private void CbEnabled_Changed(object sender, RoutedEventArgs e)
        {
            plugin.Enable(CbEnabled.IsChecked == true);

        }
    }
}

