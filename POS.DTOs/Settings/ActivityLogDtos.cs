namespace POS.DTOs.Settings
{
    public class ActivityLogQueryDto
    {
        public DateTime? FromDate { get; set; }
        public DateTime? ToDate { get; set; }
        public int? UserId { get; set; }

        /// <summary>One of the actions in <see cref="ActivityLogFiltersDto.Actions"/>.</summary>
        public string? Action { get; set; }

        /// <summary>Part of the description, the record's name or number, or the user's name.</summary>
        public string? Search { get; set; }
        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 50;
    }

    public class ActivityLogDto
    {
        public long Id { get; set; }
        public DateTime Time { get; set; }
        public int? ShopId { get; set; }
        public string? ShopName { get; set; }
        public int? UserId { get; set; }
        public string? UserName { get; set; }
        public string Action { get; set; } = default!;
        public string? Entity { get; set; }
        public string? RecordId { get; set; }
        public string? Record { get; set; }
        public string? Summary { get; set; }

        /// <summary>JSON objects of field name and value.</summary>
        public string? Before { get; set; }
        public string? After { get; set; }
    }

    public class ActivityLogFiltersDto
    {
        public List<ActivityLogUserDto> Users { get; set; } = new();
        public List<string> Actions { get; set; } = new();

        /// <summary>Entries older than this many months are deleted.</summary>
        public int KeepMonths { get; set; }
    }

    public class ActivityLogUserDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = default!;
    }
}
