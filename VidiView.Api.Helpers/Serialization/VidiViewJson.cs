using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace VidiView.Api.Serialization;

public static class VidiViewJson
{
    static JsonSerializerOptions? _default;

    /// <summary>
    /// Default options for deserializing Json response returned
    /// by a VidiView Server to the DataModel objects
    /// </summary>
    /// <remarks>
    /// The VidiView data model is serialized using source generated metadata, which is trim safe.
    /// Other types are only supported when reflection based serialization is enabled
    /// (which it is by default, unless the application is trimmed or AOT compiled).
    /// Use <see cref="CreateOptions"/> to support additional types in a trimmed application.
    /// </remarks>
    /// <returns></returns>
    public static JsonSerializerOptions DefaultOptions
    {
        get
        {
            _default ??= CreateOptions();
            return _default;
        }
    }

    /// <summary>
    /// Create a new instance of options, configured as <see cref="DefaultOptions"/>,
    /// which can additionally serialize the types provided by the specified resolvers
    /// (typically source generated <see cref="JsonSerializerContext"/> instances).
    /// </summary>
    /// <param name="additionalResolvers">Resolvers for additional types. These are consulted after the VidiView data model resolver</param>
    /// <returns></returns>
    public static JsonSerializerOptions CreateOptions(params IJsonTypeInfoResolver[] additionalResolvers)
    {
        ArgumentNullException.ThrowIfNull(additionalResolvers);

        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            PropertyNamingPolicy = new VidiViewNamingPolicy(),
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
        options.Converters.Add(new DateTimeConverter());
        options.Converters.Add(new DateTimeOffsetConverter());
        options.Converters.Add(new TimeSpanConverter());

        // Don't use the default enum converter since it throws for undefined enum values
//        options.Converters.Add(new JsonStringEnumConverter());

        options.TypeInfoResolverChain.Add(VidiViewJsonContext.Default);
        foreach (var resolver in additionalResolvers)
        {
            options.TypeInfoResolverChain.Add(resolver);
        }
        AddReflectionFallback(options);

        return options;
    }

    /// <summary>
    /// Get the serialization metadata for the specified type
    /// </summary>
    /// <exception cref="NotSupportedException">The type is not supported by the options' resolvers</exception>
    internal static JsonTypeInfo<T> GetTypeInfo<T>(this JsonSerializerOptions options)
    {
        return (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026:RequiresUnreferencedCode",
        Justification = "Only used when reflection based serialization is enabled, which is disabled by default in trimmed applications. This is the same approach as used by System.Text.Json.")]
    [UnconditionalSuppressMessage("AOT", "IL3050:RequiresDynamicCode",
        Justification = "Only used when reflection based serialization is enabled, which is disabled by default in AOT compiled applications. This is the same approach as used by System.Text.Json.")]
    private static void AddReflectionFallback(JsonSerializerOptions options)
    {
        // Preserve support for types that are not part of the VidiView data model
        // (such as types defined by the consumer of this library),
        // as long as the application allows reflection based serialization
        if (JsonSerializer.IsReflectionEnabledByDefault)
        {
            options.TypeInfoResolverChain.Add(new DefaultJsonTypeInfoResolver());
        }
    }
}
