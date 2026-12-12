namespace POS.Entities.Common
{
    /// <summary>
    /// A logo is kept in the database as a small picture ("data:image/png;base64,..."), so printing never waits for a
    /// download. The website makes it small before it is sent. Older company settings may still hold a link.
    /// </summary>
    public static class LogoImage
    {
        public const int MaxLength = 400_000; // about 300 KB of picture

        private static readonly string[] Pictures =
            ["data:image/png;base64,", "data:image/jpeg;base64,", "data:image/webp;base64,", "data:image/gif;base64,"];

        /// <returns>The logo to save, or null for none.</returns>
        public static string? Clean(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            value = value.Trim();

            var isPicture = Pictures.Any(p => value.StartsWith(p, StringComparison.OrdinalIgnoreCase));
            var isLink = !value.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && value.Length <= 500
                         && value.IndexOfAny(['<', '>', '"', '\'', ' ']) < 0;
            if (!isPicture && !isLink)
                throw new InvalidOperationException("The logo must be a PNG, JPG, WEBP or GIF picture.");
            if (value.Length > MaxLength)
                throw new InvalidOperationException("The logo is too big. Choose a picture under 300 KB.");
            return value;
        }
    }
}
