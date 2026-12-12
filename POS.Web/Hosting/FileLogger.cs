using System.Collections.Concurrent;
using System.Text;

namespace POS.Web.Hosting
{
    public class FileLoggerOptions
    {
        /// <summary>Relative folders are inside the application folder.</summary>
        public string Folder { get; set; } = "logs";
        public int KeepDays { get; set; } = 30;
    }

    /// <summary>
    /// Writes the log to one file per day, such as logs/pos-20261209.log, and deletes old files.
    /// The levels come from the normal "Logging" settings.
    /// </summary>
    [ProviderAlias("File")]
    public sealed class FileLoggerProvider : ILoggerProvider
    {
        private const string FilePrefix = "pos-";

        private readonly string _folder;
        private readonly int _keepDays;
        private readonly BlockingCollection<string> _lines = new(boundedCapacity: 10_000);
        private readonly Task _writer;

        public FileLoggerProvider(string contentRoot, FileLoggerOptions options)
        {
            _folder = Path.GetFullPath(options.Folder, contentRoot);
            _keepDays = Math.Max(1, options.KeepDays);
            _writer = Task.Factory.StartNew(WriteLoop, TaskCreationOptions.LongRunning);
        }

        public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

        public void Dispose()
        {
            _lines.CompleteAdding();
            _writer.Wait(TimeSpan.FromSeconds(5));
        }

        private void Add(string line)
        {
            // When the disk can't keep up, losing a log line is better than stopping a sale.
            try { if (!_lines.IsAddingCompleted) _lines.TryAdd(line); }
            catch (InvalidOperationException) { /* shutting down */ }
        }

        private void WriteLoop()
        {
            StreamWriter? file = null;
            var fileDay = DateTime.MinValue;

            foreach (var line in _lines.GetConsumingEnumerable())
            {
                try
                {
                    if (fileDay != DateTime.Today || file is null)
                    {
                        file?.Dispose();
                        file = null;
                        Directory.CreateDirectory(_folder);
                        DeleteOldFiles();
                        fileDay = DateTime.Today;
                        var path = Path.Combine(_folder, $"{FilePrefix}{fileDay:yyyyMMdd}.log");
                        file = new StreamWriter(
                            new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete), Encoding.UTF8);
                    }

                    file.WriteLine(line);
                    if (_lines.Count == 0) file.Flush();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Console.Error.WriteLine($"Could not write the log file in {_folder}: {ex.Message}");
                    file = null;
                }
            }
            file?.Dispose();
        }

        private void DeleteOldFiles()
        {
            var oldest = $"{FilePrefix}{DateTime.Today.AddDays(-_keepDays):yyyyMMdd}.log";
            foreach (var path in Directory.GetFiles(_folder, $"{FilePrefix}????????.log"))
                if (string.CompareOrdinal(Path.GetFileName(path), oldest) < 0)
                    File.Delete(path);
        }

        private sealed class FileLogger : ILogger
        {
            private readonly FileLoggerProvider _provider;
            private readonly string _category;

            public FileLogger(FileLoggerProvider provider, string category)
            {
                _provider = provider;
                _category = category;
            }

            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

            public void Log<TState>(
                LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {logLevel,-11} {_category}: {formatter(state, exception)}";
                _provider.Add(exception is null ? line : $"{line}{Environment.NewLine}{exception}");
            }
        }
    }
}
