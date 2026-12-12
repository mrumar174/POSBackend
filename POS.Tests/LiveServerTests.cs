using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using POS.Entities.Services.Backup;
using POS.Web.Hosting;

namespace POS.Tests
{
    public sealed class LiveServerTests : IDisposable
    {
        private readonly string _folder = Directory.CreateTempSubdirectory("pos-tests-").FullName;

        public void Dispose() => Directory.Delete(_folder, recursive: true);

        [Fact]
        public async Task An_unexpected_error_goes_to_the_log_file_and_not_to_the_user()
        {
            var context = new DefaultHttpContext();
            context.Request.Method = "POST";
            context.Request.Path = "/api/Sales";
            context.Response.Body = new MemoryStream();

            using (var provider = new FileLoggerProvider(_folder, new FileLoggerOptions()))
            using (var loggers = new LoggerFactory([provider]))
            {
                var handler = new GlobalExceptionHandler(loggers.CreateLogger<GlobalExceptionHandler>());
                Assert.True(await handler.TryHandleAsync(context, new InvalidCastException("secret detail"), default));
            }

            context.Response.Body.Position = 0;
            var answer = await new StreamReader(context.Response.Body).ReadToEndAsync();
            var log = await File.ReadAllTextAsync(Path.Combine(_folder, "logs", $"pos-{DateTime.Today:yyyyMMdd}.log"));
            var errorId = answer.Split("(Error ")[1][..8];

            Assert.Equal(500, context.Response.StatusCode);
            Assert.DoesNotContain("secret detail", answer);
            Assert.Contains("secret detail", log);
            Assert.Contains($"Error {errorId} in POST /api/Sales", log);
        }

        [Fact]
        public async Task A_backup_is_copied_and_only_old_automatic_copies_are_deleted()
        {
            var backup = Path.Combine(_folder, "POSDB_auto_new.bak");
            await File.WriteAllTextAsync(backup, "backup");
            var copies = Path.Combine(_folder, "copies");

            await BackupCopy.CopyAsync(backup, copies);
            foreach (var name in new[] { "POSDB_auto_old.bak", "POSDB_manual_old.bak", "OTHER_auto_old.bak" })
            {
                await File.WriteAllTextAsync(Path.Combine(copies, name), "old");
                File.SetLastWriteTime(Path.Combine(copies, name), DateTime.Now.AddDays(-40));
            }
            BackupCopy.DeleteOld(copies, "POSDB", keepDays: 30, (_, error) => throw error);

            Assert.Equal("backup", await File.ReadAllTextAsync(Path.Combine(copies, "POSDB_auto_new.bak")));
            Assert.Equal(
                new[] { "OTHER_auto_old.bak", "POSDB_auto_new.bak", "POSDB_manual_old.bak" },
                Directory.GetFiles(copies).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal));
        }
    }
}
