using System.Text;
using BrokerVault.Web.Features.Clients.Domain;
using BrokerVault.Web.Features.Clients.Services;
using BrokerVault.Web.Features.Properties.Domain;
using BrokerVault.Web.Features.Properties.Services;
using BrokerVault.Web.Infrastructure.Formatting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace BrokerVault.Web.Pages.Clients;

public sealed class IndexModel(ClientsService clientsService, PropertiesService propertiesService) : PageModel
{
    [BindProperty(SupportsGet = true)] public string? Search { get; set; }
    [BindProperty(SupportsGet = true)] public string Tab { get; set; } = "viewings";

    // New client + optional viewing/call appointment
    [BindProperty] public string FullName { get; set; } = string.Empty;
    [BindProperty] public string Phone { get; set; } = string.Empty;
    [BindProperty] public string? Notes { get; set; }
    [BindProperty] public DateTime? AppointmentAt { get; set; }
    [BindProperty] public FollowUpType AppointmentType { get; set; } = FollowUpType.Viewing;
    [BindProperty] public Guid? PropertyId { get; set; }
    [BindProperty] public string? AppointmentNotes { get; set; }

    public IReadOnlyList<Client> Clients { get; set; } = [];
    public IReadOnlyList<FollowUpView> FollowUps { get; set; } = [];
    public IReadOnlyList<PropertyListItem> ActiveProperties { get; set; } = [];

    public string? StatusMessage { get; set; }
    public bool IsError { get; set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        await LoadAsync(ct);
    }

    public async Task<IActionResult> OnPostAddClientAsync(CancellationToken ct)
    {
        DateTimeOffset? dueAtUtc = null;
        if (AppointmentAt.HasValue)
        {
            var local = DateTime.SpecifyKind(AppointmentAt.Value, DateTimeKind.Local);
            dueAtUtc = new DateTimeOffset(local).ToUniversalTime();
        }

        var result = await clientsService.CreateClientWithOptionalFollowUpAsync(
            FullName, Phone, Notes, dueAtUtc, AppointmentType, PropertyId, AppointmentNotes, ct);

        StatusMessage = result.Message;
        IsError = !result.Success;

        if (result.Success)
        {
            FullName = string.Empty;
            Phone = string.Empty;
            Notes = null;
            AppointmentAt = null;
            PropertyId = null;
            AppointmentNotes = null;
        }

        await LoadAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostScheduleForClientAsync(
        Guid clientId,
        DateTime dueAt,
        FollowUpType type,
        Guid? propertyId,
        string? notes,
        CancellationToken ct)
    {
        var local = DateTime.SpecifyKind(dueAt, DateTimeKind.Local);
        var res = await clientsService.AddFollowUpForClientAsync(
            clientId, new DateTimeOffset(local).ToUniversalTime(), type, propertyId, notes, ct);

        StatusMessage = res.Message;
        IsError = !res.Success;
        Tab = "viewings";
        await LoadAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostCompleteAsync(Guid followUpId, CancellationToken ct)
    {
        var ok = await clientsService.CompleteFollowUpAsync(followUpId, "تمت المعاينة / المتابعة", ct);
        StatusMessage = ok ? "تم تعليم الموعد كمكتمل." : "تعذر تحديث حالة الموعد.";
        IsError = !ok;
        await LoadAsync(ct);
        return Page();
    }

    /// <summary>
    /// Downloads a standard .ics calendar file so the broker can add the viewing reminder to their phone calendar in 1 tap.
    /// </summary>
    public async Task<IActionResult> OnGetCalendarIcsAsync(Guid followUpId, CancellationToken ct)
    {
        var item = await clientsService.GetFollowUpDetailedAsync(followUpId, ct);
        if (item is null)
            return NotFound();

        var startUtc = item.FollowUp.DueAt.ToUniversalTime();
        var endUtc = startUtc.AddHours(1);
        var kind = ArabicLabels.FollowUpTypeLabel(item.FollowUp.Type);
        var summary = EscapeIcs($"{kind}: {item.ClientName}" + (item.PropertyTitle is not null ? $" - {item.PropertyTitle}" : ""));
        var desc = EscapeIcs($"العميل: {item.ClientName} ({item.ClientPhone})\\n{item.FollowUp.Notes ?? item.RequestSummary}");
        var location = EscapeIcs(item.PropertyArea ?? "");

        var sb = new StringBuilder();
        sb.AppendLine("BEGIN:VCALENDAR");
        sb.AppendLine("VERSION:2.0");
        sb.AppendLine("PRODID:-//BrokerVault//ViewingReminder//AR");
        sb.AppendLine("BEGIN:VEVENT");
        sb.AppendLine($"UID:{item.FollowUp.Id}@brokervault.local");
        sb.AppendLine($"DTSTAMP:{DateTimeOffset.UtcNow:yyyyMMdd'T'HHmmss'Z'}");
        sb.AppendLine($"DTSTART:{startUtc:yyyyMMdd'T'HHmmss'Z'}");
        sb.AppendLine($"DTEND:{endUtc:yyyyMMdd'T'HHmmss'Z'}");
        sb.AppendLine($"SUMMARY:{summary}");
        sb.AppendLine($"DESCRIPTION:{desc}");
        if (!string.IsNullOrWhiteSpace(location))
            sb.AppendLine($"LOCATION:{location}");
        sb.AppendLine("BEGIN:VALARM");
        sb.AppendLine("TRIGGER:-PT30M");
        sb.AppendLine("ACTION:DISPLAY");
        sb.AppendLine($"DESCRIPTION:{summary}");
        sb.AppendLine("END:VALARM");
        sb.AppendLine("END:VEVENT");
        sb.AppendLine("END:VCALENDAR");

        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        return File(bytes, "text/calendar; charset=utf-8", $"viewing-{item.FollowUp.Id.ToString()[..8]}.ics");
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        Clients = await clientsService.ListClientsAsync(Search, ct);
        FollowUps = await clientsService.ListFollowUpsDetailedAsync(ct);
        ActiveProperties = await propertiesService.SearchAsync(new PropertyFilter(Status: PropertyStatus.Active), ct);
    }

    private static string EscapeIcs(string value) =>
        value.Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace("\r\n", "\\n").Replace("\n", "\\n");
}
