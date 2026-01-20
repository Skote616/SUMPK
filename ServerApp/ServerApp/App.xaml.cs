using System.Configuration;
using System.Data;
using System.Windows;

namespace ServerApp
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        private void Application_Startup (object sender, StartupEventArgs e)
        {
            // Пропускаем авторизацию для теста (позже добавим)
            MainWindow mainWindow = new MainWindow( );
            mainWindow.Show( );
        }
    }

}
