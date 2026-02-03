using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Forms;
using System.Threading;
using System.Security.Cryptography;
using System.Text;
using System.IO.Compression;
using Timer = System.Windows.Forms.Timer;
using Microsoft.VisualBasic; // Для InputBox
namespace SecureUserRegistration
{
    public partial class FormTextEditor : Form
    {
        private string currentFilePath = "";
        private string currentUser = ""; // Имя вошедшего пользователя (пример)
        private string lastOpenedPath = "";
        private AccessManager accessManager = new AccessManager();
        private Logger logger = new Logger();
        private DatabaseHelper dbHelper = new DatabaseHelper();
        // Маскированное расширение
        private const string MaskedExtension = ".secretextension";
        // File lock holder
        private FileStream lockedStream = null;
        public FormTextEditor()
        {
            InitializeComponent();
            ResetState(); // Сброс состояния в конструкторе
        }
        private void ResetState()
        {
            currentFilePath = "";
            lastOpenedPath = "";
            ReleaseExclusiveLock();
        }
        // --- Вычисление SHA256 (Base64) из строки ---
        private string ComputeHashFromString(string content)
        {
            try
            {
                byte[] bytes = Encoding.UTF8.GetBytes(content);
                using (var sha = SHA256.Create())
                {
                    byte[] hashBytes = sha.ComputeHash(bytes);
                    return Convert.ToBase64String(hashBytes);
                }
            }
            catch
            {
                return null;
            }
        }
        // --- Эксклюзивная блокировка файла (используется при открытии и редактировании) ---
        private bool AcquireExclusiveLock(string path)
        {
            try
            {
                if (!File.Exists(path))
                {
                    logger.Log($"AcquireExclusiveLock: файл не существует {path}");
                    return false;
                }
                ReleaseExclusiveLock();
                // FileShare.None — полная эксклюзивная блокировка (ни чтение, ни запись другими процессами), эквивалент dwShareMode=0 в Win32 API
                lockedStream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                logger.Log($"Эксклюзивная блокировка установлена для {path}");
                return true;
            }
            catch (IOException ioex)
            {
                logger.Log($"AcquireExclusiveLock failed (IOException) for {path}: {ioex.Message} — возможно, файл уже открыт в другом процессе");
                lockedStream = null;
                return false;
            }
            catch (Exception ex)
            {
                logger.Log($"AcquireExclusiveLock failed for {path}: {ex.Message}");
                lockedStream = null;
                return false;
            }
        }
        private void ReleaseExclusiveLock()
        {
            try
            {
                if (lockedStream != null)
                {
                    try { lockedStream.Flush(); } catch { }
                    try { lockedStream.Close(); } catch { }
                    lockedStream.Dispose();
                    lockedStream = null;
                }
            }
            catch { }
            Thread.Sleep(100); // Небольшая пауза для освобождения дескриптора Windows
        }
        // --- Загрузка содержимого файла в память: дешифрует если masked, иначе читает как текст. Возвращает content или null при ошибке. ---
        private string LoadFileContent(string path, string lastModifierId)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                bool isMasked = string.Equals(Path.GetExtension(path), MaskedExtension, StringComparison.OrdinalIgnoreCase);
                // Блокировка уже установлена снаружи, используем lockedStream
                lockedStream.Position = 0;
                string content;
                if (isMasked)
                {
                    string lastHash;
                    var dbRec = dbHelper.GetStoredFileHashRecord(dbHelper.NormalizeToDbFileName(path));
                    if (string.Equals(currentUser, lastModifierId, StringComparison.OrdinalIgnoreCase))
                    {
                        // Сначала пробуем сохранённый PasswordHash
                        lastHash = dbRec.PasswordHash;
                        if (string.IsNullOrEmpty(lastHash))
                        {
                            lastHash = dbHelper.GetPasswordHash(currentUser);
                            if (string.IsNullOrEmpty(lastHash))
                            {
                                logger.Log($"LoadFileContent: no hash for currentUser {currentUser}");
                                return null;
                            }
                        }
                    }
                    else
                    {
                        string inputPass = Interaction.InputBox("Дешифровка требуется от другого пользователя. Введите пароль для дешифровки:", "Пароль дешифровки", "");
                        if (string.IsNullOrWhiteSpace(inputPass))
                        {
                            logger.Log($"LoadFileContent: user cancelled password input for {path}");
                            return null;
                        }
                        lastHash = dbHelper.HashPassword(inputPass);
                    }
                    content = CryptoHelper.DecryptToString(lockedStream, lastHash);
                    if (content == null)
                    {
                        if (string.Equals(currentUser, lastModifierId, StringComparison.OrdinalIgnoreCase))
                        {
                            string inputPass = Interaction.InputBox("Автоматическая дешифровка не удалась. Введите пароль для дешифровки:", "Пароль дешифровки", "");
                            if (string.IsNullOrWhiteSpace(inputPass)) return null;
                            lastHash = dbHelper.HashPassword(inputPass);
                            lockedStream.Position = 0;
                            content = CryptoHelper.DecryptToString(lockedStream, lastHash);
                            if (content == null) return null;
                            logger.Log($"LoadFileContent: decrypt succeeded with input password for {path} (after auto fail)");
                        }
                        else
                        {
                            logger.Log($"LoadFileContent: decrypt failed with input password for {path}");
                            return null;
                        }
                    }
                    logger.Log($"Decrypt in memory: {path}");
                }
                else
                {
                    using (var sr = new StreamReader(lockedStream, Encoding.UTF8, true, 4096, leaveOpen: true))
                    {
                        content = sr.ReadToEnd();
                    }
                }
                lockedStream.Position = 0;
                return content;
            }
            catch (Exception ex)
            {
                logger.Log($"LoadFileContent error: {ex.Message}");
                return null;
            }
        }
        // --- Получить masked путь для файла (если .txt, меняем на .secretextension) ---
        private string GetMaskedPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            string ext = Path.GetExtension(path);
            if (string.Equals(ext, MaskedExtension, StringComparison.OrdinalIgnoreCase))
                return path;
            string baseName = Path.GetFileNameWithoutExtension(path);
            string dir = Path.GetDirectoryName(path);
            return Path.Combine(dir, baseName + MaskedExtension);
        }
        private string EnsurePathForSaving(string desiredPath)
        {
            try
            {
                if (string.IsNullOrEmpty(desiredPath))
                    return null;
                // Если путь существует — ok
                if (File.Exists(desiredPath))
                    return desiredPath;
                // Если не существует, но есть masked вариант — return masked
                string masked = GetMaskedPath(desiredPath);
                if (File.Exists(masked))
                    return masked;
                // Если ни того, ни другого нет — попробуем создать пустой файл (plaintext, но потом замаскуем)
                try
                {
                    string dir = Path.GetDirectoryName(desiredPath);
                    if (!Directory.Exists(dir))
                        Directory.CreateDirectory(dir);
                    using (var fs = new FileStream(desiredPath, FileMode.CreateNew)) { }
                    return desiredPath;
                }
                catch (Exception ex)
                {
                    logger.Log($"EnsurePathForSaving: cannot create {desiredPath}: {ex.Message}");
                    return null;
                }
            }
            catch (Exception ex)
            {
                logger.Log($"EnsurePathForSaving error: {ex.Message}");
                return null;
            }
        }
        // --- Сохранение с хэшем и маскировкой (в памяти, всегда в masked формат) ---
        private bool SaveFileWithHashAndMask(string fullPath, string content)
        {
            try
            {
                if (string.IsNullOrEmpty(fullPath) || string.IsNullOrEmpty(content))
                    return false;
                // Каноническое имя для БД (нормализованное, .txt)
                string canonicalDbFileName = dbHelper.NormalizeToDbFileName(fullPath);
                // Всегда сохраняем в masked путь
                string maskedPath = GetMaskedPath(fullPath);
                string hash = ComputeHashFromString(content);
                if (hash == null)
                {
                    logger.Log($"SaveFileWithHashAndMask: не удалось вычислить хэш содержимого");
                    return false;
                }
                string currentHashKey = dbHelper.GetPasswordHash(currentUser);
                if (string.IsNullOrEmpty(currentHashKey))
                {
                    logger.Log($"SaveFileWithHashAndMask: no hash for currentUser {currentUser}");
                    return false;
                }
                // Освобождаем блокировку перед сохранением
                ReleaseExclusiveLock();
                int maxAttempts = 3;
                for (int attempt = 0; attempt < maxAttempts; attempt++)
                {
                    // Шифруем в masked файл
                    bool encOk = CryptoHelper.EncryptStringToFile(content, maskedPath, currentHashKey);
                    if (!encOk)
                    {
                        logger.Log($"SaveFileWithHashAndMask: шифрование не удалось для {maskedPath}");
                        return false;
                    }
                    // Устанавливаем атрибуты
                    try
                    {
                        var attrs = File.GetAttributes(maskedPath);
                        attrs &= ~FileAttributes.ReadOnly;
                        attrs |= FileAttributes.Hidden;
                        File.SetAttributes(maskedPath, attrs);
                    }
                    catch { }
                    DateTime savedAt = File.GetLastWriteTimeUtc(maskedPath);
                    // Сохраняем в БД, включая currentHashKey как PasswordHash
                    bool dbOk = dbHelper.SaveFileHashRecord(canonicalDbFileName, hash, savedAt, currentUser, currentHashKey);
                    if (!dbOk)
                    {
                        logger.Log($"SaveFileWithHashAndMask: не удалось записать хэш в БД для {canonicalDbFileName}");
                        return false;
                    }
                    // Проверка согласованности
                    var stored = dbHelper.GetStoredFileHashRecord(canonicalDbFileName);
                    if (stored.Hash != null && stored.SavedAt.HasValue)
                    {
                        if (string.Equals(stored.Hash, hash, StringComparison.Ordinal) &&
                        Math.Abs((stored.SavedAt.Value - savedAt).TotalSeconds) < 3)
                        {
                            // Успех: удаляем оригинальный .txt если existed и != masked
                            if (!string.Equals(fullPath, maskedPath, StringComparison.OrdinalIgnoreCase) && File.Exists(fullPath))
                            {
                                try { File.Delete(fullPath); } catch { }
                            }
                            currentFilePath = maskedPath;
                            lastOpenedPath = maskedPath;
                            logger.Log($"{currentUser} сохранил и замаскировал {maskedPath}");
                            return true;
                        }
                        else
                        {
                            logger.Log($"SaveFileWithHashAndMask: несоответствие времени/хэша (попытка {attempt + 1})");
                            Thread.Sleep(500);
                            continue;
                        }
                    }
                    else
                    {
                        logger.Log($"SaveFileWithHashAndMask: запись в БД недоступна после Save (попытка {attempt + 1})");
                        Thread.Sleep(300);
                    }
                }
                logger.Log($"SaveFileWithHashAndMask: не удалось обеспечить согласованность после {maxAttempts} попыток");
                return false;
            }
            catch (Exception ex)
            {
                logger.Log($"SaveFileWithHashAndMask exception: {ex.Message}");
                return false;
            }
        }
        private void FormTextEditor_Load(object sender, EventArgs e)
        {
            this.Text = "Мой защищённый текстовый редактор";
            this.FormClosing += FormTextEditor_FormClosing;
        }
        private void FormTextEditor_FormClosing(object sender, FormClosingEventArgs e)
        {
            try
            {
                // Сохранение реестра
                accessManager?.SaveFilesRegistry();
            }
            catch { }
            // Освобождаем lock
            try { ReleaseExclusiveLock(); } catch { }
            ResetState(); // Сброс при закрытии
        }
        // Устанавливаем пользователя
        public void SetUser(string login, string accessLevel)
        {
            currentUser = login;
            ResetState(); // Сброс состояния при смене пользователя
        }
        // === Кнопка "Создать" ===
        private void NewFile_Click(object sender, EventArgs e)
        {
            if (ConfirmSaveChanges())
            {
                richTextBox1.Clear();
                currentFilePath = "";
                this.Text = "Новый документ - Мой текстовый редактор";
                logger.Log($"{currentUser} создал новый документ.");
            }
        }
        private (bool IsIntact, string Reason) VerifyFileIntegrityStrict(string fullPath, string plainContent)
        {
            try
            {
                if (string.IsNullOrEmpty(fullPath) || !File.Exists(fullPath))
                    return (false, "Файл не найден на диске.");
                string name = Path.GetFileName(fullPath);
                // Получаем запись из БД (hash + time + lastModifier)
                var dbRec = dbHelper.GetStoredFileHashRecord(name);
                if (dbRec.Hash == null || !dbRec.SavedAt.HasValue)
                    return (false, "Отсутствует запись о файле в базе данных.");
                // Вычисляем хэш из plainContent
                string currentHash = ComputeHashFromString(plainContent);
                if (currentHash == null)
                    return (false, "Не удалось вычислить хэш содержимого.");
                if (!string.Equals(currentHash, dbRec.Hash, StringComparison.Ordinal))
                    return (false, "Хэш содержимого не совпадает с записью в базе данных.");
                // Сверяем время файла на диске
                DateTime fileTimeUtc = File.GetLastWriteTimeUtc(fullPath);
                DateTime dbTimeUtc = dbRec.SavedAt.Value;
                double secondsDiff = Math.Abs((dbTimeUtc - fileTimeUtc).TotalSeconds);
                const double allowedSecondsTolerance = 10.0;
                if (secondsDiff > allowedSecondsTolerance)
                    return (false, $"Время сохранения не совпадает (DB: {dbTimeUtc:o}, File: {fileTimeUtc:o}).");
                return (true, "OK");
            }
            catch (Exception ex)
            {
                logger.Log($"VerifyFileIntegrityStrict exception: {ex.Message}");
                return (false, "Ошибка при проверке целостности файла.");
            }
        }
        // === Кнопка "Открыть" ===
        private void OpenFile_Click(object sender, EventArgs e)
        {
            if (!ConfirmSaveChanges())
                return;
            bool fileOpened = false;
            while (!fileOpened)
            {
                OpenFileDialog ofd = new OpenFileDialog
                {
                    Filter = "Текстовые файлы (.txt)|.txt|Все файлы (.)|.",
                    Title = "Открыть файл"
                };
                if (ofd.ShowDialog() != DialogResult.OK)
                    return;
                string requestedPath = ofd.FileName;
                string fileNameOnly = Path.GetFileName(requestedPath);
                string dbKey = dbHelper.NormalizeToDbFileName(fileNameOnly);
                if (!accessManager.CheckAccess(currentUser, dbKey, AccessAction.Read))
                {
                    MessageBox.Show("У вас нет прав на чтение этого файла. Выберите другой файл.", "Доступ запрещён", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    continue;
                }
                // Если .txt не существует, проверяем masked
                if (!File.Exists(requestedPath))
                {
                    string maskedCandidate = GetMaskedPath(requestedPath);
                    if (File.Exists(maskedCandidate))
                        requestedPath = maskedCandidate;
                    else
                    {
                        logger.Log($"OpenFile_Click: файл не найден ни в .txt, ни в masked: {requestedPath}");
                        HandleUnauthorizedAccess($"Файл не найден: {fileNameOnly}");
                        return;
                    }
                }
                string lastModifierId = dbHelper.GetLastModifierForFile(dbKey);
                // 14. Блокировка файла
                bool locked = AcquireExclusiveLock(requestedPath);
                if (!locked)
                {
                    logger.Log($"Не удалось получить эксклюзивную блокировку для {requestedPath}");
                    HandleUnauthorizedAccess($"Не удалось заблокировать файл для редактирования: {fileNameOnly} (возможно, открыт в другом процессе)");
                    return;
                }
                // 11. Дешифровка/чтение в память
                string content = LoadFileContent(requestedPath, lastModifierId);
                if (content == null)
                {
                    ReleaseExclusiveLock();
                    HandleUnauthorizedAccess($"Не удалось загрузить/дешифровать файл {fileNameOnly} (модификатор: {lastModifierId})");
                    return;
                }
                // Восстановление времени из БД если нужно (но поскольку время на файле, не трогаем)
                // Жёсткая проверка целостности
                var integrity = VerifyFileIntegrityStrict(requestedPath, content);
                if (!integrity.IsIntact)
                {
                    logger.Log($"Integrity check failed for {fileNameOnly}: {integrity.Reason}");
                    try
                    {
                        File.AppendAllText("SecurityAlerts.log", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " Integrity failure: " + fileNameOnly + " - " + integrity.Reason + Environment.NewLine);
                    }
                    catch { }
                    ReleaseExclusiveLock();
                    HandleUnauthorizedAccess($"Обнаружено несоответствие целостности {fileNameOnly} для пользователя {currentUser}: {integrity.Reason}");
                    return;
                }
                // Загрузка в редактор
                try
                {
                    richTextBox1.ReadOnly = false;
                    richTextBox1.Text = content;
                    currentFilePath = requestedPath;
                    lastOpenedPath = requestedPath;
                    this.Text = $"{Path.GetFileName(requestedPath)} - Мой текстовый редактор";
                    logger.Log($"{currentUser} открыл файл {Path.GetFileName(requestedPath)} для чтения.");
                    fileOpened = true;
                }
                catch (Exception ex)
                {
                    logger.Log($"Ошибка загрузки содержимого {requestedPath}: {ex.Message}");
                    MessageBox.Show($"Не удалось открыть файл:\n{ex.Message}", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    ReleaseExclusiveLock();
                }
            }
        }
        // === Кнопка "Сохранить" ===
        private void SaveFile_Click(object sender, EventArgs e)
        {
            if (string.IsNullOrEmpty(currentFilePath))
            {
                if (!string.IsNullOrEmpty(lastOpenedPath))
                    currentFilePath = lastOpenedPath;
                else
                {
                    SaveAsFile_Click(sender, e);
                    return;
                }
            }
            string fileNameOnly = Path.GetFileName(currentFilePath);
            if (!accessManager.CheckAccess(currentUser, fileNameOnly, AccessAction.Edit))
            {
                HandleUnauthorizedAccess($"Попытка несанкционированного редактирования {fileNameOnly} пользователем {currentUser}");
                return;
            }
            string realPath = EnsurePathForSaving(currentFilePath);
            if (realPath == null)
            {
                MessageBox.Show("Не удалось подготовить файл для записи. Проверьте права доступа.", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
                logger.Log($"SaveFile_Click: EnsurePathForSaving вернул null для {currentFilePath}");
                return;
            }
            lastOpenedPath = realPath;
            currentFilePath = realPath;
            string content = richTextBox1.Text;
            bool ok = SaveFileWithHashAndMask(realPath, content);
            if (ok)
                logger.Log($"{currentUser} сохранил и замаскировал {Path.GetFileName(currentFilePath)}");
            else
                MessageBox.Show("Не удалось надёжно сохранить файл. Проверьте логи.", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        // === Кнопка "Сохранить как" ===
        private void SaveAsFile_Click(object sender, EventArgs e)
        {
            SaveFileDialog sfd = new SaveFileDialog
            {
                Filter = "Текстовые файлы (.txt)|.txt|Все файлы (.)|.",
                Title = "Сохранить файл как"
            };
            if (sfd.ShowDialog() == DialogResult.OK)
            {
                string destFileNameOnly = Path.GetFileName(sfd.FileName);
                var subj = accessManager.GetSubject(currentUser);
                bool isCopyFromOpenFile = !string.IsNullOrEmpty(currentFilePath);
                string sourceBaseName = isCopyFromOpenFile ? Path.GetFileName(currentFilePath) : null;
                SecureFile sourceFileInfo = null;
                if (isCopyFromOpenFile)
                {
                    sourceFileInfo = accessManager.GetSecureFile(sourceBaseName);
                    if (!accessManager.CheckAccess(currentUser, sourceBaseName, AccessAction.Copy))
                    {
                        HandleUnauthorizedAccess($"Попытка несанкционированного копирования (SaveAs) {sourceBaseName} пользователем {currentUser}");
                        return;
                    }
                }
                bool destExistsInRegistry = accessManager.HasFile(destFileNameOnly);
                if (destExistsInRegistry)
                {
                    if (!accessManager.CheckAccess(currentUser, destFileNameOnly, AccessAction.Edit))
                    {
                        HandleUnauthorizedAccess($"Попытка несанкционированного перезаписи файла {destFileNameOnly} пользователем {currentUser}");
                        return;
                    }
                }
                else
                {
                    AccessLevel newFileLevel = AccessLevel.S3;
                    if (isCopyFromOpenFile && sourceFileInfo != null)
                        newFileLevel = sourceFileInfo.Level;
                    else
                        newFileLevel = subj != null ? subj.Level : AccessLevel.S3;
                    if (subj == null || subj.Level < newFileLevel)
                    {
                        HandleUnauthorizedAccess($"Попытка несанкционированного создания файла уровня {newFileLevel} (назначение {destFileNameOnly}) пользователем {currentUser} уровня {subj?.Level.ToString() ?? "null"}");
                        return;
                    }
                    try
                    {
                        accessManager.CreateFile(destFileNameOnly, newFileLevel, currentUser);
                        logger.Log($"Создан новый файл {destFileNameOnly} уровнем {newFileLevel} пользователем {currentUser}");
                    }
                    catch (Exception ex)
                    {
                        logger.Log($"Ошибка регистрации нового файла {destFileNameOnly}: {ex.Message}");
                        MessageBox.Show($"Не удалось зарегистрировать файл:\n{ex.Message}", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }
                }
                // Сохраняем содержимое в новый путь (будет замасковано внутри Save)
                currentFilePath = sfd.FileName;
                this.Text = $"{destFileNameOnly} - Мой текстовый редактор";
                lastOpenedPath = currentFilePath;
                string content = richTextBox1.Text;
                bool ok = SaveFileWithHashAndMask(currentFilePath, content);
                if (ok)
                    logger.Log($"{currentUser} сохранил файл как {destFileNameOnly} и он замаскирован.");
                else
                    MessageBox.Show("Не удалось корректно сохранить/записать хэш файла.", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
      
        // === Кнопка "Выход" ===
        private void Exit_Click(object sender, EventArgs e)
        {
            if (ConfirmSaveChanges())
                this.Close();
        }
        // === Проверка перед закрытием ===
        private bool ConfirmSaveChanges()
        {
            if (string.IsNullOrEmpty(richTextBox1.Text))
                return true;
            DialogResult result = MessageBox.Show(
            "Сохранить изменения перед выходом?",
            "Подтверждение",
            MessageBoxButtons.YesNoCancel,
            MessageBoxIcon.Question
            );
            if (result == DialogResult.Yes)
            {
                SaveFile_Click(null, EventArgs.Empty);
                return true;
            }
            else if (result == DialogResult.No)
                return true;
            else
                return false;
        }
        // === Реакция на нарушение доступа (НСД) ===
        private void HandleUnauthorizedAccess(string message)
        {
            try
            {
                MessageBox.Show(
                $"Обнаружена попытка несанкционированного доступа!\n{message}",
                "Нарушение безопасности",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error
                );
                logger.Log("!!! " + message);
                try
                {
                    File.AppendAllText("SecurityAlerts.log", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message + Environment.NewLine);
                }
                catch { }
            }
            catch { }
            this.Enabled = false;
            Timer blockTimer = new Timer { Interval = 3000 };
            blockTimer.Tick += (s, ea) =>
            {
                this.Enabled = true;
                blockTimer.Stop();
                blockTimer.Dispose();
                MessageBox.Show("Блокировка снята. Будьте осторожны с доступом.", "Информация", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            blockTimer.Start();
            ResetState();
        }
        private void richTextBox1_TextChanged(object sender, EventArgs e)
        {
        }
        private void toolStrip1_ItemClicked(object sender, ToolStripItemClickedEventArgs e)
        {
        }
    }
    // === Журнал действий ===
    public class Logger
    {
        private readonly string logFile = "UserActions.log";
        public void Log(string message)
        {
            try
            {
                File.AppendAllText(logFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
            }
            catch { }
        }
    }
    // === Вспомогательный класс для шифрования/дешифрования AES (ключ — хэш пароля в base64) с сжатием GZip ===
    public static class CryptoHelper
    {
        private static byte[] DeriveKeyFromPasswordHash(string base64Hash)
        {
            if (string.IsNullOrEmpty(base64Hash)) throw new ArgumentNullException(nameof(base64Hash));
            return Convert.FromBase64String(base64Hash);
        }
        // Дешифрует из Stream в string (в память)
        public static string DecryptToString(Stream inputStream, string passwordHash)
        {
            try
            {
                if (inputStream == null || inputStream.Position != 0) inputStream.Position = 0;
                byte[] key = DeriveKeyFromPasswordHash(passwordHash);
                byte[] iv = new byte[16];
                int read = inputStream.Read(iv, 0, iv.Length);
                if (read != iv.Length) return null;
                using (Aes aes = Aes.Create())
                {
                    aes.KeySize = 256;
                    aes.Key = key;
                    aes.IV = iv;
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.PKCS7;
                    using (var crypto = new CryptoStream(inputStream, aes.CreateDecryptor(), CryptoStreamMode.Read, leaveOpen: true))
                    using (var gzip = new GZipStream(crypto, CompressionMode.Decompress))
                    using (var ms = new MemoryStream())
                    {
                        gzip.CopyTo(ms);
                        ms.Position = 0;
                        using (var sr = new StreamReader(ms, Encoding.UTF8))
                            return sr.ReadToEnd();
                    }
                }
            }
            catch (CryptographicException cx)
            {
                try { File.AppendAllText("UserActions.log", $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} DecryptToString crypt error: {cx.Message}{Environment.NewLine}"); } catch { }
                return null;
            }
            catch (Exception ex)
            {
                try { File.AppendAllText("UserActions.log", $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} DecryptToString failed: {ex.Message}{Environment.NewLine}"); } catch { }
                return null;
            }
        }
        // Шифрует string в файл (через память)
        public static bool EncryptStringToFile(string plainText, string destEncryptedFile, string passwordHash)
        {
            try
            {
                if (File.Exists(destEncryptedFile))
                    File.Delete(destEncryptedFile);
                byte[] key = DeriveKeyFromPasswordHash(passwordHash);
                using (Aes aes = Aes.Create())
                {
                    aes.KeySize = 256;
                    aes.Key = key;
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.PKCS7;
                    aes.GenerateIV();
                    using (var fsOut = new FileStream(destEncryptedFile, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        fsOut.Write(aes.IV, 0, aes.IV.Length);
                        using (var crypto = new CryptoStream(fsOut, aes.CreateEncryptor(), CryptoStreamMode.Write))
                        using (var gzip = new GZipStream(crypto, CompressionMode.Compress))
                        using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(plainText)))
                        {
                            ms.CopyTo(gzip);
                        }
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                try { File.AppendAllText("UserActions.log", $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} EncryptStringToFile failed: {ex.Message}{Environment.NewLine}"); } catch { }
                return false;
            }
        }
    }
    // === Модель мандатного доступа ===
    public enum AccessLevel
    {
        S1 = 3,
        S2 = 2,
        S3 = 1
    }
    public enum AccessAction
    {
        Read,
        Edit,
        Copy
    }
    public class Subject
    {
        public string Name { get; set; }
        public AccessLevel Level { get; set; }
        public List<AccessAction> AllowedActions { get; set; } = new List<AccessAction>();
    }
    public class SecureFile
    {
        public string FileName { get; set; }
        public AccessLevel Level { get; set; }
        public Dictionary<string, bool> AccessMatrix { get; set; } = new Dictionary<string, bool>();
    }
    public static class AccessControl
    {
        public static bool CanRead(Subject user, SecureFile file)
        {
            if (user == null || file == null) return false;
            if (file.AccessMatrix != null && file.AccessMatrix.TryGetValue(user.Name, out bool matrixValue))
            {
                if (matrixValue) return true;
                return false;
            }
            if (!user.AllowedActions.Contains(AccessAction.Read))
                return false;
            if (user.Level == AccessLevel.S1)
                return true;
            return file.Level <= AccessLevel.S2;
        }
        public static bool CanEdit(Subject user, SecureFile file)
        {
            if (user == null || file == null) return false;
            if (file.AccessMatrix != null && file.AccessMatrix.TryGetValue(user.Name, out bool matrixValue))
            {
                if (matrixValue) return true;
                return false;
            }
            if (!user.AllowedActions.Contains(AccessAction.Edit))
                return false;
            return user.Level >= file.Level;
        }
        public static bool CanCopy(Subject user, SecureFile file)
        {
            if (user == null || file == null) return false;
            if (file.AccessMatrix != null && file.AccessMatrix.TryGetValue(user.Name, out bool matrixValue))
            {
                if (matrixValue) return true;
                return false;
            }
            if (!user.AllowedActions.Contains(AccessAction.Copy))
                return false;
            if (user.Level == AccessLevel.S1)
                return true;
            if (user.Level == AccessLevel.S2)
                return file.Level <= AccessLevel.S2;
            if (user.Level == AccessLevel.S3)
                return file.Level <= AccessLevel.S3;
            return false;
        }
    }
    public class AccessManager
    {
        private readonly string connectionString = @"Server=localhost;Database=UserRegistrationDB;Trusted_Connection=True;";
        private readonly string registryFolder;
        private readonly string registryFilePath;
        private Dictionary<string, Subject> Subjects = new Dictionary<string, Subject>(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, SecureFile> Files = new Dictionary<string, SecureFile>(StringComparer.OrdinalIgnoreCase);
        public AccessManager()
        {
            registryFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SecureTextEditor");
            registryFilePath = Path.Combine(registryFolder, "files_registry.json");
            LoadSubjectsFromDatabase();
            LoadFilesRegistry();
            if (Files == null || Files.Count == 0)
            {
                LoadDefaultFiles();
                SaveFilesRegistry();
            }
        }
        public void SaveFilesRegistry()
        {
            try
            {
                if (!Directory.Exists(registryFolder))
                    Directory.CreateDirectory(registryFolder);
                var options = new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
                };
                File.WriteAllText(registryFilePath, JsonSerializer.Serialize(Files, options));
            }
            catch (Exception ex)
            {
                try { File.AppendAllText("UserActions.log", $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} SaveFilesRegistry error: {ex.Message}{Environment.NewLine}"); } catch { }
            }
        }
        private void LoadFilesRegistry()
        {
            try
            {
                Files = new Dictionary<string, SecureFile>(StringComparer.OrdinalIgnoreCase);
                if (!File.Exists(registryFilePath))
                    return;
                var options = new JsonSerializerOptions
                {
                    Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
                };
                string json = File.ReadAllText(registryFilePath);
                var loaded = JsonSerializer.Deserialize<Dictionary<string, SecureFile>>(json, options);
                if (loaded != null)
                {
                    foreach (var kv in loaded)
                    {
                        var sf = kv.Value ?? new SecureFile { FileName = kv.Key, Level = AccessLevel.S3, AccessMatrix = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase) };
                        if (sf.AccessMatrix == null)
                            sf.AccessMatrix = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                        Files[kv.Key] = sf;
                    }
                }
            }
            catch (Exception ex)
            {
                try { File.AppendAllText("UserActions.log", $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} LoadFilesRegistry error: {ex.Message}{Environment.NewLine}"); } catch { }
            }
        }
        private void LoadSubjectsFromDatabase()
        {
            try
            {
                Subjects.Clear();
                using (SqlConnection conn = new SqlConnection(connectionString))
                {
                    conn.Open();
                    string query = "SELECT Login, AccessLevel FROM Users";
                    using (SqlCommand cmd = new SqlCommand(query, conn))
                    using (SqlDataReader reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            string login = reader.GetString(0);
                            string accessStr = reader.GetString(1);
                            AccessLevel level;
                            switch (accessStr)
                            {
                                case "S1": level = AccessLevel.S1; break;
                                case "S2": level = AccessLevel.S2; break;
                                default: level = AccessLevel.S3; break;
                            }
                            List<AccessAction> actions = new List<AccessAction> { AccessAction.Read, AccessAction.Edit, AccessAction.Copy };
                            Subjects[login] = new Subject { Name = login, Level = level, AllowedActions = actions };
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Ошибка загрузки пользователей из БД: {ex.Message}", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        private void LoadDefaultFiles()
        {
            var fa = new SecureFile { FileName = "Fa.txt", Level = AccessLevel.S1, AccessMatrix = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase) };
            var fb = new SecureFile { FileName = "Fb.txt", Level = AccessLevel.S2, AccessMatrix = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase) };
            var fc = new SecureFile { FileName = "Fc.txt", Level = AccessLevel.S3, AccessMatrix = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase) };
            if (Subjects != null && Subjects.Count > 0)
            {
                foreach (var subj in Subjects.Values)
                {
                    if (subj.Level >= AccessLevel.S1) fa.AccessMatrix[subj.Name] = true;
                    if (subj.Level >= AccessLevel.S2) fb.AccessMatrix[subj.Name] = true;
                    if (subj.Level >= AccessLevel.S3) fc.AccessMatrix[subj.Name] = true;
                }
            }
            Files["Fa.txt"] = fa;
            Files["Fb.txt"] = fb;
            Files["Fc.txt"] = fc;
        }
        public bool HasFile(string fileName) => Files.ContainsKey(Path.GetFileName(fileName));
        public Subject GetSubject(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            return Subjects.ContainsKey(name) ? Subjects[name] : null;
        }
        public SecureFile GetSecureFile(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return null;
            Files.TryGetValue(Path.GetFileName(fileName), out SecureFile sf);
            return sf;
        }
        public void CreateFile(string fileName, AccessLevel level, string owner)
        {
            string baseName = Path.GetFileName(fileName);
            if (Files.ContainsKey(baseName)) return;
            var f = new SecureFile { FileName = baseName, Level = level, AccessMatrix = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase) };
            if (Subjects != null && Subjects.Count > 0)
            {
                foreach (var subj in Subjects.Values)
                {
                    if (subj.Level >= f.Level)
                        f.AccessMatrix[subj.Name] = true;
                }
            }
            if (!string.IsNullOrEmpty(owner))
                f.AccessMatrix[owner] = true;
            Files[baseName] = f;
            SaveFilesRegistry();
        }
        public bool CheckAccess(string userName, string fileName, AccessAction action)
        {
            string baseName = Path.GetFileName(fileName);
            Subject user = null;
            if (!string.IsNullOrEmpty(userName))
                Subjects.TryGetValue(userName, out user);
            if (!Files.ContainsKey(baseName))
            {
                if (action == AccessAction.Edit)
                {
                    if (user != null)
                        return user.AllowedActions.Contains(AccessAction.Edit) || user.Level == AccessLevel.S3;
                    return false;
                }
                return false;
            }
            SecureFile file = Files[baseName];
            if (user == null)
            {
                if (!string.IsNullOrEmpty(userName) && file.AccessMatrix != null &&
                file.AccessMatrix.TryGetValue(userName, out bool allowedInMatrix) && allowedInMatrix)
                    return true;
                return false;
            }
            if (action == AccessAction.Read)
                return AccessControl.CanRead(user, file);
            else if (action == AccessAction.Edit)
                return AccessControl.CanEdit(user, file);
            else if (action == AccessAction.Copy)
                return AccessControl.CanCopy(user, file);
            else
                return false;
        }
        public void RegisterFile(string fileName, AccessLevel level, string owner)
        {
            CreateFile(fileName, level, owner);
        }
    }
}