namespace VidiView.Api.DataModel;

[ExcludeFromCodeCoverage]
public record MimeType
{
    [JsonPropertyName("mime-type")]
    public string Type { get; init; } = string.Empty;

    public string Extension { get; init; } = string.Empty;

    public string[]? AltExtensions { get; init; }

    public string? Description { get; init; }

    public MimeTypeFlags Flags { get; init; }

    public bool AllowUpload { get; init; }

    public override string ToString() => Type;


    [JsonIgnore]
    public bool IsVideoType => Type.StartsWith("video/", StringComparison.Ordinal);

    [JsonIgnore]
    public bool IsImageType => Type.StartsWith("image/", StringComparison.Ordinal);

    [JsonIgnore]
    public bool IsAudioType => Type.StartsWith("audio/", StringComparison.Ordinal);

    [JsonIgnore]
    public bool IsDicomType => Type.StartsWith("application/dicom", StringComparison.Ordinal);
}
