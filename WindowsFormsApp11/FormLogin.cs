using System;
using System.Text;
using System.Drawing;
using System.Windows.Forms;
using System.Diagnostics;

namespace SecureUserRegistration
{
    public partial class FormLogin : Form
    {
        private DatabaseHelper db = new DatabaseHelper();
        private int failedAttempts = 0;
        private bool captchaRequired = false;
        private string currentCaptcha = "";
        private Bitmap captchaImage;

        public FormLogin()
        {
            try
            {
                DeviceChecker.EnsureDeviceBinding();
            }
            catch (Exception ex)
            {
                ShowMessage("Ошибка доступа", ex.Message, MessageBoxIcon.Error);
                Environment.Exit(0);
            }

            InitializeComponent();
        }

        // === Единый метод отображения сообщений с увеличенным шрифтом ===
        private void ShowMessage(string title, string message, MessageBoxIcon icon)
        {
            Form msgForm = new Form
            {
                Width = 420,
                Height = 250,
                Text = title,
                StartPosition = FormStartPosition.CenterParent,
                Font = new Font("Segoe UI", 12, FontStyle.Regular),
                BackColor = Color.White,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false
            };

            Label lblMessage = new Label
            {
                Text = message,
                AutoSize = false,
                Left = 80,
                Top = 10,
                Width = 320,
                Height = 100,
                Font = new Font("Segoe UI", 12, FontStyle.Regular),
                TextAlign = ContentAlignment.MiddleCenter
            };

            PictureBox iconBox = new PictureBox
            {
                Left = 20,
                Top = 50,
                Width = 48,
                Height = 48,
                SizeMode = PictureBoxSizeMode.StretchImage
            };

            switch (icon)
            {
                case MessageBoxIcon.Error:
                    iconBox.Image = SystemIcons.Error.ToBitmap();
                    break;
                case MessageBoxIcon.Warning:
                    iconBox.Image = SystemIcons.Warning.ToBitmap();
                    break;
                case MessageBoxIcon.Information:
                    iconBox.Image = SystemIcons.Information.ToBitmap();
                    break;
            }

            Button btnOK = new Button
            {
                Text = "OK",
                Left = 150,
                Top = 120,
                Width = 120,
                Height = 50,
                Font = new Font("Segoe UI", 12, FontStyle.Bold),
                DialogResult = DialogResult.OK
            };

            msgForm.Controls.Add(lblMessage);
            msgForm.Controls.Add(iconBox);
            msgForm.Controls.Add(btnOK);
            msgForm.AcceptButton = btnOK;

            msgForm.ShowDialog();
        }

        // === Генерация капчи ===
        private string GenerateCaptchaText()
        {
            const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            var rand = new Random();
            var sb = new StringBuilder();
            for (int i = 0; i < 5; i++)
                sb.Append(chars[rand.Next(chars.Length)]);
            return sb.ToString();
        }

        private Bitmap GenerateCaptchaImage(string captchaText)
        {
            int width = 250, height = 80;
            Bitmap bmp = new Bitmap(width, height);
            Graphics g = Graphics.FromImage(bmp);
            Random rand = new Random();

            g.Clear(Color.AliceBlue);

            // Добавляем шум
            for (int i = 0; i < 40; i++)
            {
                int x1 = rand.Next(width);
                int y1 = rand.Next(height);
                int x2 = rand.Next(width);
                int y2 = rand.Next(height);
                g.DrawLine(new Pen(Color.LightGray, 1), x1, y1, x2, y2);
            }

            // Пишем текст
            using (Font font = new Font("Consolas", 36, FontStyle.Bold))
            using (Brush brush = new SolidBrush(Color.FromArgb(rand.Next(0, 100), rand.Next(0, 100), rand.Next(0, 100))))
            {
                g.DrawString(captchaText, font, brush, new PointF(10, 10));
            }

            // Ещё немного шума
            for (int i = 0; i < 200; i++)
            {
                int x = rand.Next(width);
                int y = rand.Next(height);
                bmp.SetPixel(x, y, Color.FromArgb(rand.Next(256), rand.Next(256), rand.Next(256)));
            }

            g.Dispose();
            return bmp;
        }

        // === Окно капчи ===
        private void ShowCaptcha()
        {
            currentCaptcha = GenerateCaptchaText();
            captchaImage = GenerateCaptchaImage(currentCaptcha);

            Form captchaForm = new Form
            {
                Width = 420,
                Height = 320,
                Text = "Проверка пользователя",
                StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false,
                Font = new Font("Segoe UI", 12, FontStyle.Regular)
            };

            Label lblInfo = new Label
            {
                Text = "Введите символы с картинки:",
                Left = 30,
                Top = 20,
                Width = 350,
                Height = 30
            };

            PictureBox picCaptcha = new PictureBox
            {
                Left = 60,
                Top = 60,
                Width = 250,
                Height = 80,
                Image = captchaImage,
                SizeMode = PictureBoxSizeMode.StretchImage,
                BorderStyle = BorderStyle.FixedSingle
            };

            TextBox txtInput = new TextBox
            {
                Left = 60,
                Top = 160,
                Width = 250,
                Font = new Font("Consolas", 14, FontStyle.Bold)
            };

            Button btnRefresh = new Button
            {
                Text = "Обновить",
                Left = 40,
                Top = 210,
                Width = 150,
                Height = 45
            };

            Button btnOk = new Button
            {
                Text = "OK",
                Left = 220,
                Top = 210,
                Width = 150,
                Height = 45,
                DialogResult = DialogResult.OK
            };

            btnRefresh.Click += (s, e) =>
            {
                currentCaptcha = GenerateCaptchaText();
                captchaImage = GenerateCaptchaImage(currentCaptcha);
                picCaptcha.Image = captchaImage;
            };

            captchaForm.Controls.Add(lblInfo);
            captchaForm.Controls.Add(picCaptcha);
            captchaForm.Controls.Add(txtInput);
            captchaForm.Controls.Add(btnRefresh);
            captchaForm.Controls.Add(btnOk);
            captchaForm.AcceptButton = btnOk;

            if (captchaForm.ShowDialog() == DialogResult.OK)
            {
                if (!string.Equals(txtInput.Text.Trim(), currentCaptcha, StringComparison.OrdinalIgnoreCase))
                {
                    ShowMessage("Ошибка", "Неверно введена капча! Повторите попытку.", MessageBoxIcon.Error);
                    captchaRequired = true;
                }
                else
                {
                    captchaRequired = false;
                    failedAttempts = 0;
                    ShowMessage("Успех", "Капча подтверждена. Можете войти снова.", MessageBoxIcon.Information);
                }
            }
            else
            {
                captchaRequired = true;
            }
        }

        // === Обработка входа ===
        private void btnLogin_Click(object sender, EventArgs e)
        {
            if (captchaRequired)
            {
                ShowCaptcha();
                return;
            }

            if (db.LoginUser(txtLogin.Text, txtPassword.Text))
            {

                try
                {
                    string userLevel = db.GetUserAccessLevel(txtLogin.Text);

                    ShowMessage("Информация", $"Успешный вход! Ваш уровень доступа: {userLevel}", MessageBoxIcon.Information);

                    FormTextEditor editor = new FormTextEditor();
                    editor.SetUser(txtLogin.Text, userLevel);
                    editor.ShowDialog();
                }
                catch (Exception ex)
                {
                    ShowMessage("Ошибка", $"Ошибка при запуске текстового редактора: {ex.Message}", MessageBoxIcon.Error);
                }
            }
            else
            {
                failedAttempts++;
                if (failedAttempts >= 3)
                {
                    captchaRequired = true;
                    ShowCaptcha();
                }
                else
                {
                    ShowMessage("Ошибка", $"Ошибка: неверный логин или пароль! Осталось попыток: {3 - failedAttempts}", MessageBoxIcon.Warning);
                }
            }
        }

        private void btnRegister_Click(object sender, EventArgs e)
        {
            FormRegister regForm = new FormRegister();
            regForm.ShowDialog();
        }

        private void FormLogin_Load_1(object sender, EventArgs e) { }
        private void txtLogin_TextChanged(object sender, EventArgs e) { }

        private void FormLogin_Load(object sender, EventArgs e)
        {

        }
    }
}
