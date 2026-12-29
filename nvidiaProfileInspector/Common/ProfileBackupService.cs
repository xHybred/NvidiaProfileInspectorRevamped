using nvidiaProfileInspector.Common.Helper;
using nvidiaProfileInspector.Native.NVAPI2;
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace nvidiaProfileInspector.Common
{
    /// <summary>
    /// Keeps copies of the whole driver profile database in the driver's own text format.
    /// A .nip export drops the predefined flags and some application details, so it cannot
    /// bring back a deleted NVIDIA profile.
    /// </summary>
    public class ProfileBackupService
    {
        private const int MaxBackups = 20;
        private const string BackupPattern = "profiles-*.txt.gz";

        private readonly DrsImportService _importService;

        public ProfileBackupService(DrsImportService importService)
        {
            _importService = importService;
        }

        private static string BackupFolder => Path.Combine(
            UserSettings.GetProductDataFolder(),
            NvapiDrsWrapper.Instance.IsMockMode ? "backups-mock" : "backups");

        public string Create()
        {
            var folder = Directory.CreateDirectory(BackupFolder);
            var backupFile = Path.Combine(folder.FullName, $"profiles-{DateTime.Now:yyyyMMdd-HHmmss-fff}.txt.gz");
            var tempFile = TempFile.GetTempFileName();

            try
            {
                _importService.ExportAllProfilesToNvidiaTextFile(tempFile);

                using (var source = File.OpenRead(tempFile))
                using (var target = File.Create(backupFile))
                using (var gzip = new GZipStream(target, CompressionLevel.Fastest))
                    source.CopyTo(gzip);
            }
            catch
            {
                File.Delete(backupFile);
                throw;
            }
            finally
            {
                File.Delete(tempFile);
            }

            DeleteOldBackups(folder);
            return backupFile;
        }

        public void Restore(string backupFile)
        {
            _importService.ImportAllProfilesFromNvidiaTextFile(backupFile);
        }

        private static void DeleteOldBackups(DirectoryInfo folder)
        {
            foreach (var file in folder.GetFiles(BackupPattern).OrderByDescending(x => x.Name).Skip(MaxBackups))
            {
                try
                {
                    file.Delete();
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                }
            }
        }
    }
}
