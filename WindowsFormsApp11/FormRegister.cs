using System;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace SecureUserRegistration
{
    public partial class FormRegister : Form
    {
        private DatabaseHelper db = new DatabaseHelper();

        public FormRegister()
        {
            InitializeComponent();

            // Устанавливаем маску для телефона
            txtPhone.Mask = "+0 (000) 000-00-00";
            txtPhone.PromptChar = '_';
        }

        private void btnRegister_Click(object sender, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(txtLogin.Text) ||
                string.IsNullOrWhiteSpace(txtPassword.Text) ||
                string.IsNullOrWhiteSpace(txtFullName.Text) ||
                string.IsNullOrWhiteSpace(txtPhone.Text) ||
                string.IsNullOrWhiteSpace(txtEmail.Text) ||
                string.IsNullOrWhiteSpace(txtAddress.Text))
            {
                MessageBox.Show("Все поля обязательны для заполнения!");
                return;
            }

            // Проверка: логин = ровно 4 цифры
            if (!Regex.IsMatch(txtLogin.Text, @"^\d{4}$"))
            {
                MessageBox.Show("Логин должен содержать ровно 4 цифры!");
                return;
            }

            // Проверка: пароль = ровно 6 символов (цифры, латиница, кириллица)
            if (!Regex.IsMatch(txtPassword.Text, @"^[A-Za-zА-Яа-я0-9]{6}$"))
            {
                MessageBox.Show("Пароль должен содержать ровно 6 символов (буквы латиницы/кириллицы и/или цифры)!");
                return;
            }

            // Проверка корректности телефона (после применения маски)
            string cleanedPhone = txtPhone.Text.Replace(" ", "").Replace("(", "").Replace(")", "").Replace("-", "");
            if (!Regex.IsMatch(cleanedPhone, @"^\+\d{11,13}$"))
            {
                MessageBox.Show("Введите корректный номер телефона в формате: +7 (XXX) XXX-XX-XX");
                return;
            }

            // Проверка корректности email
            if (!Regex.IsMatch(txtEmail.Text,
                @"^[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}$"))
            {
                MessageBox.Show("Введите корректный адрес электронной почты!");
                return;
            }

            // Фиксированный уровень доступа
            string accessLevel = "S3";

            // Проверяем результат регистрации
            bool success = db.RegisterUser(
                txtLogin.Text,
                txtPassword.Text,
                txtFullName.Text,
                txtPhone.Text,
                txtEmail.Text,
                txtAddress.Text,
                accessLevel
            );

            if (success)
            {
                MessageBox.Show("Регистрация прошла успешно!");
                this.Close();
            }
            else
            {
                MessageBox.Show("Ошибка при регистрации! Такой логин или e-mail уже существует.");
            }
        }

        private void FormRegister_Load(object sender, EventArgs e)
        {
            txtEmail.MaxLength = 100;
            txtPhone.BeepOnError = true;
        }

        private void txtPhone_MaskInputRejected(object sender, MaskInputRejectedEventArgs e)
        {
        }

        private void txtFullName_TextChanged(object sender, EventArgs e)
        {
        }
    }
}
