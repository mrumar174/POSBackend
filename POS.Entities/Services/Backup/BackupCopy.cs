namespace POS.Entities.Services.Backup
{
    /// <summary>Keeps a second copy of the backups on another machine or in a folder that syncs to the cloud.</summary>
    public static class BackupCopy
    {
        public static async Task CopyAsync(string backupPath, string copyFolder)
        {
            Directory.CreateDirectory(copyFolder);
            var target = Path.Combine(copyFolder, Path.GetFileName(backupPath));

            // Under another name until it is complete, so half a file never looks like a backup.
            var unfinished = target + ".part";
            await using (var from = new FileStream(backupPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, useAsync: true))
            await using (var to = new FileStream(unfinished, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, useAsync: true))
                await from.CopyToAsync(to);

            if (new FileInfo(unfinished).Length != new FileInfo(backupPath).Length)
                throw new IOException("The copy is not complete.");
            File.Move(unfinished, target, overwrite: true);
        }

        /// <summary>Deletes automatic backups older than the given number of days. Manual backups stay.</summary>
        public static void DeleteOld(string folder, string databaseName, int keepDays, Action<string, Exception> onError)
        {
            var oldest = DateTime.Now.AddDays(-keepDays);
            foreach (var file in new DirectoryInfo(folder).GetFiles($"{databaseName}_auto_*.bak").Where(f => f.LastWriteTime < oldest))
            {
                try { file.Delete(); }
                catch (Exception ex) { onError(file.Name, ex); }
            }
        }
    }
}
