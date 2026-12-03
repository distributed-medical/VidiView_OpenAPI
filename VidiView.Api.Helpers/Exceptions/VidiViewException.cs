using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Text.Json;
using VidiView.Api.DataModel;
using VidiView.Api.Serialization;

namespace VidiView.Api.Exceptions;

/// <summary>
/// This is the base VidiView exception class
/// </summary>
[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)]
public class VidiViewException : Exception
{
    /// <summary>
    /// Instantiate a VidiView exception from the problem details received
    /// </summary>
    /// <param name="problem"></param>
    /// <returns></returns>
    public static Exception Factory(HttpStatusCode httpError, ProblemDetails problem, Uri? requestedUri)
    {
        // Check if we can instantiate the specific exception type
        problem ??= new ProblemDetails();

        try
        {
            if (!int.TryParse(problem.ErrorCode, out int errorCode))
            {
                errorCode = (int)httpError;
            }

            bool isVidiViewException = problem.Type.StartsWith(ProblemDetails.VidiViewExceptionUri);
            bool isGenericException = problem.Type.StartsWith(ProblemDetails.GenericExceptionUri);

            IReadOnlyDictionary<string, JsonElement> props = DeserializeProperties(problem.RawResponse);

            if (isVidiViewException)
            {
                var typeName = problem.Type.Replace(ProblemDetails.VidiViewExceptionUri, string.Empty);

                // Check if we have a local definition of this exception
                if (KnownExceptions.TryGetValue(typeName, out var factory))
                {
                    var exc = factory(problem.Detail);

                    // The properties are init only, so they are assigned using reflection.
                    // This is trim safe, since public properties of all types derived from
                    // VidiViewException are preserved by the DynamicallyAccessedMembers attribute.
                    // Note that Exception declares its own GetType(), so object.GetType() must be called
                    // for the annotation to flow
                    var type = ((object)exc).GetType();
                    type.GetProperty(nameof(ErrorCode))?
                        .SetValue(exc, errorCode);
                    type.GetProperty(nameof(HttpStatusCode))?
                        .SetValue(exc, httpError);
                    type.GetProperty(nameof(Problem))?
                        .SetValue(exc, problem);
                    type.GetProperty(nameof(RequestedUri))?
                        .SetValue(exc, requestedUri);
                    type.GetProperty(nameof(ThrownServerSide))?
                        .SetValue(exc, true);
                    type.GetProperty(nameof(Properties))?
                        .SetValue(exc, props);

                    // Set all properties we can find
                    var additionalProps = type.GetProperties(BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.Instance);
                    foreach (var prop in additionalProps)
                    {
                        if (problem.TryGetPropertyValue(prop.PropertyType, prop.Name, VidiViewJson.DefaultOptions, out var value))
                        {
                            try
                            {
                                prop.SetValue(exc, value);
                            }
                            catch
                            {
                                Debug.Assert(false, $"Failed to set property {prop.Name} of type {prop.PropertyType}");
                            }
                        }
                    }

                    return exc;
                }
            }

            string message = string.IsNullOrWhiteSpace(problem?.Detail) ? $"{(int)httpError} {httpError}" : problem.Detail;
            return new VidiViewException(errorCode, message)
            {
                ErrorCode = errorCode,
                HttpStatusCode = httpError,
                Problem = problem,
                RequestedUri = requestedUri,
                ThrownServerSide = true,
                Properties = props
            };
        }
        catch
        {
            // Failed to create exception
            Debug.Assert(false);

            return new Exception($"Failed to instantiate corresponding exception class. Details {problem?.Detail ?? "<null>"}");
        }
    }

    /// <summary>
    /// Exceptions that can be instantiated from a problem details response, keyed by
    /// the type name as reported by the server (case insensitive).
    /// </summary>
    /// <remarks>
    /// This replaces the previous reflection based lookup, which is not trim safe.
    /// When adding a new exception with a constructor accepting a message, also add it here.
    /// </remarks>
    internal static readonly IReadOnlyDictionary<string, Func<string, VidiViewException>> KnownExceptions =
        new Dictionary<string, Func<string, VidiViewException>>(StringComparer.OrdinalIgnoreCase)
        {
            [nameof(E1003_AccessDeniedException)] = m => new E1003_AccessDeniedException(m),
            [nameof(E1004_TimeoutException)] = m => new E1004_TimeoutException(m),
            [nameof(E1005_UnsupportedVersionException)] = m => new E1005_UnsupportedVersionException(m),
            [nameof(E1007_DeviceNotGrantedAccessException)] = m => new E1007_DeviceNotGrantedAccessException(m),
            [nameof(E1008_ScopeNotGrantedException)] = m => new E1008_ScopeNotGrantedException(m),
            [nameof(E1010_InvalidLicenseException)] = m => new E1010_InvalidLicenseException(m),
            [nameof(E1030_NotSupportedException)] = m => new E1030_NotSupportedException(m),
            [nameof(E1031_ArgumentException)] = m => new E1031_ArgumentException(m),
            [nameof(E1032_TooManyRecordsException)] = m => new E1032_TooManyRecordsException(m),
            [nameof(E1034_ConcurrentUpdateException)] = m => new E1034_ConcurrentUpdateException(m),
            [nameof(E1036_SettingReadOnlyException)] = m => new E1036_SettingReadOnlyException(m),
            [nameof(E1037_FieldReadOnlyException)] = m => new E1037_FieldReadOnlyException(m),
            [nameof(E1038_FieldRequiredException)] = m => new E1038_FieldRequiredException(m),
            [nameof(E1039_DeserializeException)] = m => new E1039_DeserializeException(m),
            [nameof(E1311_InsufficientDiskSpaceException)] = m => new E1311_InsufficientDiskSpaceException(m),
            [nameof(E1400_ConnectServerException)] = m => new E1400_ConnectServerException(m),
            [nameof(E1401_NoResponseFromServerException)] = m => new E1401_NoResponseFromServerException(m),
            [nameof(E1402_NoVidiViewServerException)] = m => new E1402_NoVidiViewServerException(m),
            [nameof(E1403_InvalidCertificateException)] = m => new E1403_InvalidCertificateException(m),
            [nameof(E1406_InvalidUriException)] = m => new E1406_InvalidUriException(m),
            [nameof(E1407_UnsupportedVersionException)] = m => new E1407_UnsupportedVersionException(m),
            [nameof(E1505_SettingNotAvailableException)] = m => new E1505_SettingNotAvailableException(m),
            [nameof(E1510_DecryptDataException)] = m => new E1510_DecryptDataException(m),
            [nameof(E1630_AnnotationNotSupportedException)] = m => new E1630_AnnotationNotSupportedException(m),
            [nameof(E1710_DuplicateKeyException)] = m => new E1710_DuplicateKeyException(m),
            [nameof(E1712_NotFoundException)] = m => new E1712_NotFoundException(m),
            [nameof(E1716_ImageNotAssociatedWithStudyException)] = m => new E1716_ImageNotAssociatedWithStudyException(m),
            [nameof(E1717_ImageNotVerifiedException)] = m => new E1717_ImageNotVerifiedException(m),
            [nameof(E1718_ReferenceViolationException)] = m => new E1718_ReferenceViolationException(m),
            [nameof(E1723_DuplicateException)] = m => new E1723_DuplicateException(m),
            [nameof(E1731_UnidentifiedStudyException)] = m => new E1731_UnidentifiedStudyException(m),
            [nameof(E1734_ContentTypeNotSupportedException)] = m => new E1734_ContentTypeNotSupportedException(m),
            [nameof(E1735_ImageNotFoundException)] = m => new E1735_ImageNotFoundException(m),
            [nameof(E1736_ImageAlreadyUploadedException)] = m => new E1736_ImageAlreadyUploadedException(m),
            [nameof(E1737_ImageFileNotFoundException)] = m => new E1737_ImageFileNotFoundException(m),
            [nameof(E1738_StudyNotFoundException)] = m => new E1738_StudyNotFoundException(m),
            [nameof(E1740_MediaFileNotPresentException)] = m => new E1740_MediaFileNotPresentException(m),
            [nameof(E1741_MediaFileIsExternalException)] = m => new E1741_MediaFileIsExternalException(m),
            [nameof(E1744_PatientIdNotUniqueException)] = m => new E1744_PatientIdNotUniqueException(m),
            [nameof(E1745_PatientNotFoundException)] = m => new E1745_PatientNotFoundException(m),
            [nameof(E1747_CreatePatientNotAllowedException)] = m => new E1747_CreatePatientNotAllowedException(m),
            [nameof(E1748_DifferentPatientException)] = m => new E1748_DifferentPatientException(m),
            [nameof(E1753_ChecksumMismatchException)] = m => new E1753_ChecksumMismatchException(m),
            [nameof(E1756_AmbiguousPatientIdException)] = m => new E1756_AmbiguousPatientIdException(m),
            [nameof(E1757_StudyDeletedException)] = m => new E1757_StudyDeletedException(m),
            [nameof(E1758_StudyTypeNotSupportedException)] = m => new E1758_StudyTypeNotSupportedException(m),
            [nameof(E1759_MediaTypeNotSupportedException)] = m => new E1759_MediaTypeNotSupportedException(m),
            [nameof(E1760_DepartmentNotFoundException)] = m => new E1760_DepartmentNotFoundException(m),
            [nameof(E1770_UserNotFoundException)] = m => new E1770_UserNotFoundException(m),
            [nameof(E1790_StudyLockedException)] = m => new E1790_StudyLockedException(m),
            [nameof(E1791_StudyAssignedException)] = m => new E1791_StudyAssignedException(m),
            [nameof(E1800_AuthenticationRequiredException)] = m => new E1800_AuthenticationRequiredException(m),
            [nameof(E1801_InvalidUsernameOrPasswordException)] = m => new E1801_InvalidUsernameOrPasswordException(m),
            [nameof(E1803_AuthenticationFailedException)] = m => new E1803_AuthenticationFailedException(m),
            [nameof(E1805_InvalidLogonTokenException)] = m => new E1805_InvalidLogonTokenException(m),
            [nameof(E1808_LogonTokenExpiredException)] = m => new E1808_LogonTokenExpiredException(m),
            [nameof(E1813_LogonMethodNotAllowedException)] = m => new E1813_LogonMethodNotAllowedException(m),
            [nameof(E1815_LoginWithPinFailedException)] = m => new E1815_LoginWithPinFailedException(m),
            [nameof(E1820_ApiKeyRequiredException)] = m => new E1820_ApiKeyRequiredException(m),
            [nameof(E1821_InvalidApiKeyException)] = m => new E1821_InvalidApiKeyException(m),
            [nameof(E1931_ZeroLengthFileException)] = m => new E1931_ZeroLengthFileException(m),
            [nameof(E2106_WorklistDateNotAllowedException)] = m => new E2106_WorklistDateNotAllowedException(m),
            [nameof(E2120_SnapshotsNotSupportedException)] = m => new E2120_SnapshotsNotSupportedException(m),
            [nameof(E2121_VideoNotSupportedException)] = m => new E2121_VideoNotSupportedException(m),
            [nameof(E2123_MaximumDurationExceededException)] = m => new E2123_MaximumDurationExceededException(m),
            [nameof(E2180_FileTransferInProgressException)] = m => new E2180_FileTransferInProgressException(m),
        };

    private static Dictionary<string, JsonElement> DeserializeProperties(string rawValue)
    {
        if (!string.IsNullOrEmpty(rawValue))
        {
            try
            {
                // Deserialize additional properties
                using var jdoc = JsonDocument.Parse(rawValue);
                var result = jdoc.RootElement.EnumerateObject()
                    .SelectMany(p => GetLeaves(null, p))
                    .ToDictionary(k => k.Path, v => v.P.Value.Clone()); //Clone so that we can use the values outside of using

                result.Remove("type");
                result.Remove("title");
                result.Remove("detail");
                result.Remove("description");
                result.Remove("error-code");
                return result;
            }
            catch
            {
                Debug.Assert(false);
            }
        }

        return new Dictionary<string, JsonElement>();
    }

    private static IEnumerable<(string Path, JsonProperty P)> GetLeaves(string? path, JsonProperty p)
    {
        path = (path == null) ? p.Name : path + "." + p.Name;
        if (p.Value.ValueKind != JsonValueKind.Object)
        {
            yield return (Path: path, P: p);
        }
        else
        {
            foreach (JsonProperty child in p.Value.EnumerateObject())
            {
                foreach (var leaf in GetLeaves(path, child))
                {
                    yield return leaf;
                }
            }
        }
    }

    public VidiViewException(int errorCode, string message)
        : base(message)
    {
        ErrorCode = errorCode;
    }

    protected VidiViewException(int errorCode, string message, Exception? innerException)
        : base(message, innerException)
    {
        ErrorCode = errorCode;
    }

    /// <summary>
    /// VidiView error code
    /// </summary>
    public int ErrorCode { get; init; }

    /// <summary>
    /// The corresponding Http status code
    /// </summary>
    public HttpStatusCode HttpStatusCode { get; init; }

    /// <summary>
    /// The raw problem details
    /// </summary>
    public ProblemDetails? Problem { get; init; }

    /// <summary>
    /// The requested URI that resulted in this error
    /// </summary>
    public Uri? RequestedUri { get; init; }

    /// <summary>
    /// True if the server was thrown on the server and deserialized client side
    /// </summary>
    public bool ThrownServerSide { get; init; }

    /// <summary>
    /// Raw Json properties
    /// </summary>
    internal IReadOnlyDictionary<string, JsonElement>? Properties { get; init; }
}
