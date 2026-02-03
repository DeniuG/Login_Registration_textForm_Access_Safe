using System;
using System.Data.SqlClient;
using System.Security.Cryptography;
using System.Text;
using System.IO;
using System.Windows.Forms;
namespace SecureUserRegistration
{
    public class DatabaseHelper
    {
        // Подключение к SQL Server — при необходимости замените на ваш connection string
        private string connectionString = @"Server=localhost;Database=UserRegistrationDB;Trusted_Connection=True;";
        // === Утилиты ===
        public string NormalizeToDbFileName(string fileName)
        {
            if (string.IsNullOrEmpty(fileName))
                return fileName;
            // Убираем путь
            string fn = Path.GetFileName(fileName);
            // Удаляем все "внешние" расширения и суффиксы в цикле, чтобы корректно обработать e.g. name_revealed.txt, name_tmp_save.txt, name.secretextension
            string baseName = fn;
            // Обрежем стандартные расширения многократно
            while (true)
            {
                string ext = Path.GetExtension(baseName);
                if (string.IsNullOrEmpty(ext)) break;
                baseName = Path.GetFileNameWithoutExtension(baseName);
            }
            // Убираем известные суффиксы
            string[] suffixes = new[] { "_revealed", "_tmp_save" };
            foreach (var s in suffixes)
            {
                if (baseName.EndsWith(s, StringComparison.OrdinalIgnoreCase))
                {
                    baseName = baseName.Substring(0, baseName.Length - s.Length);
                }
            }
            // Результат всегда с .txt
            return baseName + ".txt";
        }
        // === Password hashing ===
        public string HashPassword(string password)
        {
            using (SHA256 sha256 = SHA256.Create())
            {
                byte[] inputBytes = Encoding.UTF8.GetBytes(password ?? string.Empty);
                byte[] hashBytes = sha256.ComputeHash(inputBytes);
                return Convert.ToBase64String(hashBytes);
            }
        }
        // === Получение хэша пароля по логину ===
        public string GetPasswordHash(string login)
        {
            try
            {
                using (SqlConnection conn = new SqlConnection(connectionString))
                {
                    conn.Open();
                    string query = "SELECT PasswordHash FROM Users WHERE Login=@login";
                    using (SqlCommand cmd = new SqlCommand(query, conn))
                    {
                        cmd.Parameters.AddWithValue("@login", login);
                        object result = cmd.ExecuteScalar();
                        return result?.ToString();
                    }
                }
            }
            catch (Exception ex)
            {
                try { File.AppendAllText("UserActions.log", $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} GetPasswordHash error: {ex}{Environment.NewLine}"); } catch { }
                return null;
            }
        }
        public bool RegisterUser(string login, string password, string fullName,
        string phone, string email, string address,
        string accessLevel = "S3")
        {
            if (string.IsNullOrWhiteSpace(login) || string.IsNullOrWhiteSpace(password))
            {
                MessageBox.Show("Логин и пароль обязательны.", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            try
            {
                using (SqlConnection conn = new SqlConnection(connectionString))
                {
                    conn.Open();
                    // Проверка, существует ли уже пользователь (по логину или email)
                    string checkQuery = "SELECT COUNT(*) FROM Users WHERE Login=@login OR Email=@mail";
                    using (SqlCommand checkCmd = new SqlCommand(checkQuery, conn))
                    {
                        checkCmd.Parameters.AddWithValue("@login", login);
                        checkCmd.Parameters.AddWithValue("@mail", email ?? (object)DBNull.Value);
                        int count = (int)checkCmd.ExecuteScalar();
                        if (count > 0)
                        {
                            MessageBox.Show("Пользователь с таким логином или e-mail уже существует!", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            return false;
                        }
                    }
                    // Хэшируем пароль и вставляем пользователя
                    string passwordHash = HashPassword(password);
                    string insertQuery = @"
INSERT INTO Users (Login, PasswordHash, FullName, Phone, Email, Address, AccessLevel)
VALUES (@login, @pass, @fullName, @phone, @mail, @addr, @access)";
                    using (SqlCommand cmd = new SqlCommand(insertQuery, conn))
                    {
                        cmd.Parameters.AddWithValue("@login", login);
                        cmd.Parameters.AddWithValue("@pass", passwordHash);
                        cmd.Parameters.AddWithValue("@fullName", fullName ?? (object)DBNull.Value);
                        cmd.Parameters.AddWithValue("@phone", phone ?? (object)DBNull.Value);
                        cmd.Parameters.AddWithValue("@mail", email ?? (object)DBNull.Value);
                        cmd.Parameters.AddWithValue("@addr", address ?? (object)DBNull.Value);
                        cmd.Parameters.AddWithValue("@access", accessLevel ?? "S3");
                        cmd.ExecuteNonQuery();
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Ошибка регистрации: {ex.Message}", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
                try { File.AppendAllText("UserActions.log", $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} RegisterUser error: {ex}{Environment.NewLine}"); } catch { }
                return false;
            }
        }
        public bool LoginUser(string login, string password)
        {
            try
            {
                using (SqlConnection conn = new SqlConnection(connectionString))
                {
                    conn.Open();
                    string query = "SELECT PasswordHash FROM Users WHERE Login=@login";
                    using (SqlCommand cmd = new SqlCommand(query, conn))
                    {
                        cmd.Parameters.AddWithValue("@login", login);
                        object result = cmd.ExecuteScalar();
                        if (result == null)
                            return false;
                        string storedHash = result.ToString();
                        string enteredHash = HashPassword(password);
                        return storedHash == enteredHash;
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Ошибка авторизации: {ex.Message}", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
                try { File.AppendAllText("UserActions.log", $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} LoginUser error: {ex}{Environment.NewLine}"); } catch { }
                return false;
            }
        }
        public string GetUserAccessLevel(string login)
        {
            try
            {
                using (SqlConnection conn = new SqlConnection(connectionString))
                {
                    conn.Open();
                    string query = "SELECT AccessLevel FROM Users WHERE Login=@login";
                    using (SqlCommand cmd = new SqlCommand(query, conn))
                    {
                        cmd.Parameters.AddWithValue("@login", login);
                        object result = cmd.ExecuteScalar();
                        return result?.ToString() ?? "S3";
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Ошибка при получении уровня доступа: {ex.Message}", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
                try { File.AppendAllText("UserActions.log", $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} GetUserAccessLevel error: {ex}{Environment.NewLine}"); } catch { }
                return "S3";
            }
        }
        public bool UpdateUserAccessLevel(string login, string newAccessLevel)
        {
            try
            {
                using (SqlConnection conn = new SqlConnection(connectionString))
                {
                    conn.Open();
                    string query = "UPDATE Users SET AccessLevel=@level WHERE Login=@login";
                    using (SqlCommand cmd = new SqlCommand(query, conn))
                    {
                        cmd.Parameters.AddWithValue("@login", login);
                        cmd.Parameters.AddWithValue("@level", newAccessLevel);
                        int affected = cmd.ExecuteNonQuery();
                        return affected > 0;
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Ошибка изменения уровня доступа: {ex.Message}", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
                try { File.AppendAllText("UserActions.log", $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} UpdateUserAccessLevel error: {ex}{Environment.NewLine}"); } catch { }
                return false;
            }
        }
        private void EnsureFileHashesTableExists()
        {
            try
            {
                using (SqlConnection conn = new SqlConnection(connectionString))
                {
                    conn.Open();
                    string createSql = @"
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[FileHashes]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[FileHashes](
[FileName] NVARCHAR(260) NOT NULL PRIMARY KEY,
[Hash] NVARCHAR(256) NOT NULL,
[SavedAt] DATETIME NOT NULL,
[LastModifier] NVARCHAR(100) NULL,
[PasswordHash] NVARCHAR(256) NULL
);
END";
                    using (SqlCommand cmd = new SqlCommand(createSql, conn))
                        cmd.ExecuteNonQuery();
                }
            }
            catch (Exception ex)
            {
                // Логируем, не ломаем UI
                try { File.AppendAllText("UserActions.log", $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} EnsureFileHashesTableExists failed: {ex}{Environment.NewLine}"); } catch { }
            }
        }

        public bool SaveFileHashRecord(string fileName, string hash, DateTime savedAt, string lastModifier, string PasswordHash)
        {
            try
            {
                EnsureFileHashesTableExists();
                string dbKey = NormalizeToDbFileName(fileName);
                using (SqlConnection conn = new SqlConnection(connectionString))
                {
                    conn.Open();
                    string upsert = @"
IF EXISTS (SELECT 1 FROM FileHashes WHERE FileName = @name)
UPDATE FileHashes SET [Hash] = @hash, [SavedAt] = @savedAt, [LastModifier] = @modifier, [PasswordHash] = @lastPassHash WHERE FileName = @name;
ELSE
INSERT INTO FileHashes (FileName, [Hash], [SavedAt], [LastModifier], [PasswordHash]) VALUES (@name, @hash, @savedAt, @modifier, @lastPassHash);";
                    using (SqlCommand cmd = new SqlCommand(upsert, conn))
                    {
                        cmd.Parameters.AddWithValue("@name", dbKey);
                        cmd.Parameters.AddWithValue("@hash", hash ?? string.Empty);
                        cmd.Parameters.AddWithValue("@savedAt", savedAt);
                        cmd.Parameters.AddWithValue("@modifier", (object)lastModifier ?? DBNull.Value);
                        cmd.Parameters.AddWithValue("@lastPassHash", (object)PasswordHash ?? DBNull.Value);
                        cmd.ExecuteNonQuery();
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Ошибка записи хэша файла: {ex.Message}", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
                try { File.AppendAllText("UserActions.log", $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} SaveFileHashRecord error: {ex}{Environment.NewLine}"); } catch { }
                return false;
            }
        }
        public (string Hash, DateTime? SavedAt, string LastModifier, string PasswordHash) GetStoredFileHashRecord(string fileName)
        {
            try
            {
                EnsureFileHashesTableExists();
                string dbKey = NormalizeToDbFileName(fileName);
                using (SqlConnection conn = new SqlConnection(connectionString))
                {
                    conn.Open();
                    string q = "SELECT [Hash], [SavedAt], [LastModifier], [PasswordHash] FROM FileHashes WHERE FileName = @name";
                    using (SqlCommand cmd = new SqlCommand(q, conn))
                    {
                        cmd.Parameters.AddWithValue("@name", dbKey);
                        using (SqlDataReader reader = cmd.ExecuteReader())
                        {
                            if (reader.Read())
                            {
                                string hash = reader.IsDBNull(0) ? null : reader.GetString(0);
                                DateTime savedAt = reader.IsDBNull(1) ? DateTime.MinValue : reader.GetDateTime(1);
                                string modifier = reader.IsDBNull(2) ? null : reader.GetString(2);
                                string lastPassHash = reader.IsDBNull(3) ? null : reader.GetString(3);
                                return (hash, savedAt, modifier, lastPassHash);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                try { File.AppendAllText("UserActions.log", $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} GetStoredFileHashRecord error: {ex}{Environment.NewLine}"); } catch { }
            }
            return (null, null, null, null);
        }
        public string GetLastModifierForFile(string fileName)
        {
            try
            {
                var rec = GetStoredFileHashRecord(fileName);
                return rec.LastModifier;
            }
            catch (Exception ex)
            {
                try { File.AppendAllText("UserActions.log", $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} GetLastModifierForFile error: {ex}{Environment.NewLine}"); } catch { }
                return null;
            }
        }
    }
}