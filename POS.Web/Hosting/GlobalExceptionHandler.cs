using Microsoft.AspNetCore.Diagnostics;

namespace POS.Web.Hosting
{
    /// <summary>
    /// Last stop for every error a controller did not handle: the details go to the log,
    /// the user gets a simple message with a number to find them there.
    /// </summary>
    public class GlobalExceptionHandler : IExceptionHandler
    {
        private readonly ILogger<GlobalExceptionHandler> _logger;

        public GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) => _logger = logger;

        public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
        {
            // The browser went away, nobody is waiting for an answer.
            if (exception is OperationCanceledException && context.RequestAborted.IsCancellationRequested)
                return true;

            var errorId = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
            _logger.LogError(exception, "Error {ErrorId} in {Method} {Path}", errorId, context.Request.Method, context.Request.Path);

            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            await context.Response.WriteAsJsonAsync(
                new { message = $"Something went wrong. Please try again. (Error {errorId})", errorId }, cancellationToken);
            return true;
        }
    }
}
