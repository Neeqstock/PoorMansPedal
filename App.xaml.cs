using System.Windows;
using PoorMansPedal.Host;

namespace PoorMansPedal
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            
            // Ensure settings directory exists
            var settings = SettingsManager.Load();
            SettingsManager.Save(settings);
        }
    }
}
