using BunonBrain.Application.ExcelAi.Upload;

namespace BunonBrain.Application.Dtos.ExcelAi;

/// <summary>Ask for an upload slot. <see cref="SizeBytes"/> is the file's size as the browser reports it (checked again after upload).</summary>
public sealed record ExcelAiUploadInit(Guid? FactoryId, Guid SessionId, string? FileName, long SizeBytes);

/// <summary>
/// Where and how to send the file. <see cref="Mode"/> is <c>direct</c> (PUT to private storage with a signed URL;
/// the file never passes through the API) or <c>api</c> (PUT to the API, when direct upload is off).
/// Send exactly <see cref="Headers"/>. <see cref="ExpiresAt"/>: the slot's deadline.
/// </summary>
public sealed record ExcelAiUploadSlotDto(string Mode, string Url, string Method, IReadOnlyDictionary<string, string> Headers, DateTimeOffset ExpiresAt, long MaxBytes);

public sealed record ExcelAiUploadInitDto(ExcelAiDatasetDto Dataset, ExcelAiUploadSlotDto Upload);

/// <summary>
/// A dataset (uploaded file or internal snapshot). <see cref="Status"/>: <c>AWAITING_UPLOAD</c>, <c>PARSING</c>,
/// <c>MAPPING_NEEDED</c>, <c>READY</c>, <c>REJECTED</c> (see <see cref="RejectCode"/>, i18n <c>excelAi.reject.&lt;code&gt;</c>)
/// or <c>DELETED</c>. <see cref="RejectParams"/>: values for the message (e.g. <c>maxMb</c>), null when none.
/// <see cref="IsOwner"/>: the caller uploaded it (only the owner maps or deletes it).
/// </summary>
public sealed record ExcelAiDatasetDto(
    Guid Id, Guid SessionId, Guid FactoryId, string Origin, string FileName, long SizeBytes, string Status,
    string? RejectCode, IReadOnlyDictionary<string, string>? RejectParams,
    DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, bool IsOwner, uint Version);

/// <summary>
/// A dataset with its sheets, profile (types, quality, proposed mapping) and confirmed mapping.
/// Profile is null until the file is parsed; Mapping is empty until confirmed. Snapshot: for internal snapshots only.
/// </summary>
public sealed record ExcelAiDatasetDetailDto(
    ExcelAiDatasetDto Dataset,
    IReadOnlyList<SheetInfo> Sheets,
    DatasetProfile? Profile,
    DatasetMapping Mapping,
    System.Text.Json.JsonElement? Snapshot,
    IReadOnlyList<ExcelAiConceptDto> Concepts);

/// <summary>A concept a column can be mapped to, with the column type it needs.</summary>
public sealed record ExcelAiConceptDto(string Id, string Type);

/// <summary>Confirm or edit the mapping of one sheet: column name → concept id (null or "" = not mapped).</summary>
public sealed record ExcelAiMappingWrite(string? Sheet, IReadOnlyDictionary<string, string?>? Columns, uint? ExpectedVersion);
