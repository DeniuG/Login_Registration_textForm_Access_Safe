using System;
using System.Windows.Forms;

namespace SecureUserRegistration
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            try
            {
                DeviceChecker.EnsureDeviceBinding();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Ошибка запуска", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            var db = new DatabaseHelper();

            Application.Run(new FormLogin());
        }
    }
}
