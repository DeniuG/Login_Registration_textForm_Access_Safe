using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SecureUserRegistration
{
    public static class DeviceChecker
    {
        private const string ConfigFile = "config.ini";                  // внешний файл конфигураций
        private const string PredefinedLicense = "ABC-123-XYZ-789";      // предустановленный номер лицензии
        private const string SectionHeader = "[CONFIG]";
        private static bool alreadyChecked = false;

        // Получение идентификатора устройства из реестра Windows
        public static string GetMachineGuid()
        {
            try
            {
                using (var key = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)
                                   .OpenSubKey(@"SOFTWARE\\Microsoft\\Cryptography"))
                {
                    return key?.GetValue("MachineGuid")?.ToString() ?? "0";
                }
            }
            catch
            {
                return "0";
            }
        }

        // Основная процедура проверки устройства и лицензии
        public static void EnsureDeviceBinding()
        {
            if (alreadyChecked)
                return;

            alreadyChecked = true;

            int runCounter = 0;
            string storedDeviceId = "0";
            string currentDeviceId = GetMachineGuid();

            // === Первый запуск ===
            if (!File.Exists(ConfigFile))
            {
                ShowBigMessage("Первый запуск программы.", "Информация", MessageBoxIcon.Information);

                string license = PromptForLicense();
                if (string.IsNullOrWhiteSpace(license))
                {
                    ShowBigMessage("Ошибка: номер лицензии не введён. Запуск запрещён.",
                                   "Ошибка", MessageBoxIcon.Error);
                    Environment.Exit(1);
                }

                // Проверка лицензионного номера
                if (!string.Equals(license, PredefinedLicense, StringComparison.OrdinalIgnoreCase))
                {
                    ShowBigMessage("Ошибка: неверный номер лицензии. Запуск запрещён.",
                                   "Ошибка", MessageBoxIcon.Error);
                    Environment.Exit(1);
                }

                storedDeviceId = currentDeviceId;
                runCounter = 1;

                SaveConfig(runCounter, storedDeviceId);
                ShowBigMessage("Лицензия подтверждена. Конфигурация создана.",
                               "Успех", MessageBoxIcon.Information);
                return;
            }

            // Последующие запуски
            string[] lines = File.ReadAllLines(ConfigFile);
            foreach (string line in lines)
            {
                if (line.StartsWith("i="))
                    int.TryParse(line.Substring(2).Trim(), out runCounter);
                else if (line.StartsWith("idust*="))
                    storedDeviceId = line.Substring(7).Trim();
            }

            // Проверка идентификатора устройства
            if (!string.Equals(currentDeviceId, storedDeviceId, StringComparison.OrdinalIgnoreCase))
            {
                ShowBigMessage("Ошибка: устройство не совпадает с зарегистрированным. Запуск запрещён.",
                               "Ошибка", MessageBoxIcon.Error);
                Environment.Exit(1);
            }

            runCounter++;
            SaveConfig(runCounter, storedDeviceId);
        }

        // Сохранение конфигурации в файл
        private static void SaveConfig(int runCounter, string deviceId)
        {
            using (StreamWriter sw = new StreamWriter(ConfigFile, false))
            {
                sw.WriteLine(SectionHeader);
                sw.WriteLine($"i={runCounter}");        // счётчик запусков
                sw.WriteLine($"idust*={deviceId}");     // идентификатор устройства
            }
        }

        // Универсальный кастомный MessageBox с большим шрифтом
        private static void ShowBigMessage(string message, string title, MessageBoxIcon icon)
        {
            Form msgForm = new Form
            {
                Width = 450,
                Height = 180,
                StartPosition = FormStartPosition.CenterScreen,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false,
                Text = title,
                Font = new Font("Segoe UI", 12, FontStyle.Regular)
            };

            Label lblMessage = new Label
            {
                Left = 25,
                Top = 25,
                Width = 380,
                Height = 70,
                Text = message,
                Font = new Font("Segoe UI", 12, FontStyle.Regular),
                AutoSize = false
            };

            Button btnOk = new Button
            {
                Text = "OK",
                Left = 160,
                Top = 95,
                Width = 120,
                Height = 40,
                Font = new Font("Segoe UI", 12, FontStyle.Bold),
                DialogResult = DialogResult.OK
            };

            msgForm.Controls.Add(lblMessage);
            msgForm.Controls.Add(btnOk);
            msgForm.AcceptButton = btnOk;

            msgForm.ShowDialog();
        }

        // Окно для запроса лицензии (только при первом запуске)
        private static string PromptForLicense()
        {
            Form form = new Form
            {
                Width = 500,
                Height = 250,
                Text = "Активация лицензии",
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterScreen,
                MaximizeBox = false,
                MinimizeBox = false,
                Font = new Font("Segoe UI", 12, FontStyle.Regular)
            };

            Label label = new Label
            {
                Left = 30,
                Top = 30,
                Width = 420,
                Height = 35,
                Text = "Введите номер лицензии:",
                Font = new Font("Segoe UI", 12, FontStyle.Regular)
            };

            TextBox textBox = new TextBox
            {
                Left = 30,
                Top = 70,
                Width = 420,
                Font = new Font("Consolas", 14, FontStyle.Bold)
            };

            Button okButton = new Button
            {
                Text = "OK",
                Left = 190,
                Width = 120,
                Top = 130,
                Height = 45,
                Font = new Font("Segoe UI", 12, FontStyle.Bold),
                DialogResult = DialogResult.OK
            };

            form.Controls.Add(label);
            form.Controls.Add(textBox);
            form.Controls.Add(okButton);
            form.AcceptButton = okButton;

            return form.ShowDialog() == DialogResult.OK ? textBox.Text.Trim() : string.Empty;
        }
    }
}
