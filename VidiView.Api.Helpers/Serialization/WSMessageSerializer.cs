using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq.Expressions;
using System.Text.Json;
using VidiView.Api.WSMessaging;

namespace VidiView.Api.Serialization;

public static class WSMessageSerializer
{
    /// <summary>
    /// The message types defined by this library. These are resolved without reflection
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, Type> BuiltInMessageTypes = new[]
    {
        typeof(AnnotationDeletedMessage),
        typeof(AnnotationUpdatedMessage),
        typeof(AuthenticateMessage),
        typeof(AuthenticateReplyMessage),
        typeof(ConferenceActiveMessage),
        typeof(ConferenceAdvertisementMessage),
        typeof(ConferencePointerMessage),
        typeof(ConferenceSourceStateMessage),
        typeof(EchoMessage),
        typeof(EchoReplyMessage),
        typeof(MediaFileDeletedMessage),
        typeof(MediaFileFavouriteMessage),
        typeof(MediaFileUpdatedMessage),
        typeof(PseudonymizeMessage),
        typeof(QueuedItemDeletedMessage),
        typeof(QueuedItemUpdatedMessage),
        typeof(RestoreFileStatusMessage),
        typeof(StudyBeginReviewMessage),
        typeof(StudyCreatedMessage),
        typeof(StudyDeletedMessage),
        typeof(StudyEndReviewMessage),
        typeof(StudyUnderReviewMessage),
        typeof(StudyUpdatedMessage),
    }.ToDictionary(t => t.ToString());

    private static readonly ConcurrentDictionary<string, Type> _resolvedTypes = new ConcurrentDictionary<string, Type>(BuiltInMessageTypes);

    /// <summary>
    /// The options used to serialize and deserialize messages
    /// </summary>
    /// <remarks>
    /// In a trimmed application, external message types added using <see cref="AddMessageType"/>
    /// must also be supported by these options. Use <see cref="VidiViewJson.CreateOptions"/> to
    /// include your own source generated <see cref="System.Text.Json.Serialization.JsonSerializerContext"/>
    /// </remarks>
    public static JsonSerializerOptions Options { get; set; } = VidiViewJson.DefaultOptions;

    /// <summary>
    /// Add external message type that is not enumerated by this library
    /// </summary>
    /// <param name="messageType"></param>
    /// <param name="type"></param>
    /// <exception cref="NotSupportedException"></exception>
    /// <remarks>
    /// In a trimmed application, external message types are only resolved if added using this method.
    /// </remarks>
    public static void AddMessageType(string messageType, Type type)
    {
        if (!type.IsAssignableTo(typeof(IWSMessage)))
        {
            throw new NotSupportedException($"The specified message type does not implement {typeof(IWSMessage).ToString()}");
        }

        _resolvedTypes[messageType] = type;
    }

    /// <summary>
    /// Serialize message to Json utf-8 byte array
    /// </summary>
    /// <param name="message"></param>
    /// <returns></returns>
    public static byte[] Serialize(this IWSMessage message)
    {
        return JsonSerializer.SerializeToUtf8Bytes(message, Options.GetTypeInfo(message.GetType()));
    }

    /// <summary>
    /// Deserialize byte buffer into a message
    /// </summary>
    /// <param name="buffer"></param>
    /// <param name="message"></param>
    /// <returns></returns>
    public static bool TryDeserialize(Span<byte> buffer, out IWSMessage? message)
    {
        return TryDeserialize(buffer, null, out message);
    }

    /// <summary>
    /// Deserialize byte buffer into a message
    /// </summary>
    /// <param name="buffer"></param>
    /// <param name="logger"></param>
    /// <param name="message"></param>
    /// <returns></returns>
    public static bool TryDeserialize(Span<byte> buffer, ILogger? logger, out IWSMessage? message)
    {
        var options = Options ?? VidiViewJson.DefaultOptions;
        string propertyName = options.PropertyNamingPolicy?.ConvertName(nameof(IWSMessage.MessageType))
            ?? nameof(IWSMessage.MessageType);

        try
        {
            var deserializedModel = JsonSerializer.Deserialize(buffer, VidiViewJsonContext.Default.JsonElement);
            if (deserializedModel.TryGetProperty(propertyName, out var messageType))
            {
                var typeName = messageType.GetString();
                if (typeName != null)
                {
                    try
                    {
                        var tp = ResolveMessageType(typeName);
                        message = deserializedModel.Deserialize(options.GetTypeInfo(tp)) as IWSMessage;
                        return message != null;
                    }
                    catch (NotSupportedException ex)
                    {
                        logger?.LogDebug(ex, "Unsupported message type {type}", typeName);
                    }
                    catch (Exception ex)
                    {
                        logger?.LogWarning(ex, "Failed to deserialize message {type}", typeName);
                    }
                }
            }
            else
            {
                logger?.LogDebug("Cannot deserialize message without MessageType property");
            }
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Failed to deserialize Json");
        }

        message = null;
        return false;
    }

    /// <summary>
    /// Resolve the message type from the registered message types. If not registered, and reflection
    /// is enabled, this will look through all loaded assemblies to find a 
    /// type matching the name and that implements IWSMessage
    /// </summary>
    /// <param name="typeName"></param>
    /// <returns></returns>
    /// <exception cref="NotSupportedException"></exception>
    private static Type ResolveMessageType(string typeName)
    {
        if (_resolvedTypes.TryGetValue(typeName, out var type))
        {
            return type;
        }

        try
        {
            type = FindTypeUsingReflection(typeName);
        }
        catch (Exception ex)
        {
            throw new NotSupportedException($"Unable to resolve type {typeName}. You can add it using AddMessageType() function", ex);
        }

        if (type == null)
        {
            throw new NotSupportedException($"Unable to resolve type {typeName}. You can add it using AddMessageType() function");
        }

        if (!type.IsAssignableTo(typeof(IWSMessage)))
        {
            throw new NotSupportedException($"The specified message type does not implement {typeof(IWSMessage).ToString()}");
        }

        _resolvedTypes.TryAdd(typeName, type);
        return type;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026:RequiresUnreferencedCode",
        Justification = "Only used when reflection based serialization is enabled, which is disabled by default in trimmed applications. Message types must then be registered using AddMessageType()")]
    [UnconditionalSuppressMessage("AOT", "IL3050:RequiresDynamicCode",
        Justification = "Only used when reflection based serialization is enabled, which is disabled by default in AOT compiled applications. Message types must then be registered using AddMessageType()")]
    private static Type? FindTypeUsingReflection(string typeName)
    {
        // A type found this way can't be deserialized anyway unless reflection based
        // serialization is enabled, so tie the type discovery to the same feature switch.
        // This allows the trimmer to remove the code below.
        if (!JsonSerializer.IsReflectionEnabledByDefault)
        {
            return null;
        }

        // Find type implementing the IWSMessage
        return FindType(typeName).First();
    }

    [RequiresUnreferencedCode("Searches all loaded assemblies for the type")]
    [RequiresDynamicCode("Constructs generic types at runtime")]
    private static IEnumerable<Type> FindType(string typeName)
    {
        string[]? genericTypeParams = ExtractGenericTypeParameters(ref typeName);

        if (genericTypeParams == null)
        {
            return FindConcreteType(typeName);
        }
        else
        {
            // Little more work for a generic type
            Type prototype = FindPrototypeType(typeName, genericTypeParams);

            // Recursive lookup for generic type parameters
            Type[] args = new Type[genericTypeParams.Length];
            for (int i = 0; i < genericTypeParams.Length; i++)
            {
                args[i] = FindType(genericTypeParams[i]).FirstOrDefault()
                    ?? throw new TypeLoadException($"Failed to load type {genericTypeParams[i]}");
            }

            return new[] { prototype.MakeGenericType(args) };
        }
    }

    [RequiresUnreferencedCode("Searches all loaded assemblies for the type")]
    private static Type FindPrototypeType(string typeName, string[] genericTypeParams)
    {
        var allTypes = EnumerateAllTypes();
        var messageType = from t in allTypes
                          where (t.IsGenericType
                                && t.ToString().StartsWith(typeName + '`' + genericTypeParams.Length.ToString()))
                          select t;

        return messageType.FirstOrDefault()
            ?? throw new TypeLoadException($"Failed to load type {messageType}");
    }

    [RequiresUnreferencedCode("Searches all loaded assemblies for the type")]
    private static IEnumerable<Type> FindConcreteType(string typeName)
    {
        // Check if the type exists locally, or in Core
        var type = Type.GetType(typeName, false);
        if (type != null)
            return new[] { type };

        var allTypes = EnumerateAllTypes();

        return from t in allTypes
               where (t.ToString() == typeName)
               select t;
    }

    [RequiresUnreferencedCode("Enumerates all types in all loaded assemblies")]
    private static IEnumerable<Type> EnumerateAllTypes()
    {
        // Enumerate all types
        return AppDomain.CurrentDomain
            .GetAssemblies()
            .SelectMany(a =>
            {
                // We must catch exceptions here, as some assemblies may not be loaded correctly
                try
                {
                    return a.GetTypes();
                }
                catch
                {
                    return Array.Empty<Type>();
                }
            });
    }

    /// <summary>
    /// Extract generic type parameter information
    /// </summary>
    /// <param name="typeName"></param>
    /// <returns></returns>
    private static string[]? ExtractGenericTypeParameters(ref string typeName)
    {
        string[]? genericTypeParams = null;
        var genericTypeSeparator = typeName.IndexOf('`');
        if (genericTypeSeparator > -1)
        {
            var s = typeName.Substring(genericTypeSeparator + 1);
            s = s.Substring(s.IndexOf('[') + 1); // Remove parameter count and leading '['
            Debug.Assert(s[s.Length - 1] == ']');
            s = s.Substring(0, s.Length - 1); // Strip last ']'

            genericTypeParams = s.Split(',');
            typeName = typeName.Substring(0, genericTypeSeparator);
        }

        return genericTypeParams;
    }
}