using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using VidiView.Api.DataModel;
using VidiView.Api.Exceptions;
using VidiView.Api.Serialization;
using VidiView.Api.WSMessaging;

namespace VidiView.Api.Helpers.Test.Serialization;

/// <summary>
/// Verifies that the trim safe (source generated / registry based) code paths
/// cover the data model and behave the same as the reflection based ones
/// </summary>
[TestClass]
public class TrimSafeSerializationTest
{
    /// <summary>
    /// Options as they will behave in a trimmed application, i.e. without reflection fallback
    /// </summary>
    private static readonly JsonSerializerOptions SourceGenOnlyOptions = new(VidiViewJson.DefaultOptions)
    {
        TypeInfoResolver = VidiViewJsonContext.Default
    };

    private static readonly JsonSerializerOptions ReflectionOnlyOptions = new(VidiViewJson.DefaultOptions)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver()
    };

    private static IEnumerable<Type> SerializableDataModelTypes()
    {
        return typeof(ProblemDetails).Assembly.GetExportedTypes()
            .Where(t => t.IsClass || (t.IsValueType && !t.IsEnum))
            .Where(t => !t.IsAbstract && !t.IsGenericTypeDefinition)
            .Where(t => !t.IsAssignableTo(typeof(JsonConverter)) && !t.IsAssignableTo(typeof(Attribute)))
            .Where(t => t.Namespace == typeof(ProblemDetails).Namespace || t.Namespace == typeof(IWSMessage).Namespace);
    }

    [TestMethod]
    public void All_DataModel_Types_Have_Source_Generated_Metadata()
    {
        var missing = SerializableDataModelTypes()
            .Where(t => VidiViewJsonContext.Default.GetTypeInfo(t) == null)
            .Select(t => t.FullName)
            .ToList();

        Assert.IsEmpty(missing, "Add [JsonSerializable] to VidiViewJsonContext for: " + string.Join(", ", missing));
    }

    [TestMethod]
    public void Source_Generated_Metadata_Matches_Reflection()
    {
        var differences = new List<string>();
        foreach (var type in SerializableDataModelTypes())
        {
            var sg = SourceGenOnlyOptions.GetTypeInfo(type);
            var rf = ReflectionOnlyOptions.GetTypeInfo(type);

            if (sg.Kind != rf.Kind)
            {
                differences.Add($"{type}: Kind {sg.Kind} != {rf.Kind}");
                continue;
            }

            var sgProps = sg.Properties.Select(Describe).ToList();
            var rfProps = rf.Properties.Select(Describe).ToList();
            if (!sgProps.SequenceEqual(rfProps))
            {
                differences.Add($"{type}:\n  source gen: {string.Join(", ", sgProps)}\n  reflection: {string.Join(", ", rfProps)}");
            }
        }

        Assert.IsEmpty(differences, string.Join("\n", differences));

        static string Describe(JsonPropertyInfo p)
            => $"{p.Name}:{p.PropertyType.Name}:{(p.Get != null ? "g" : "")}{(p.Set != null ? "s" : "")}:{p.CustomConverter?.GetType().Name}:{p.IsExtensionData}:{p.IsRequired}";
    }

    [TestMethod]
    public void Serialize_Without_Reflection_Equals_Reflection()
    {
        var study = new Study
        {
            StudyId = new Guid("6b1d2ecf-7c2e-4b8e-9a2c-0d8a3b9b7f11"),
            AccessionNumber = "ACC-1",
            Description = "Test study",
        };

        var sg = JsonSerializer.Serialize(study, SourceGenOnlyOptions);
        var rf = JsonSerializer.Serialize(study, ReflectionOnlyOptions);
        Assert.AreEqual(rf, sg);

        var roundtrip = JsonSerializer.Deserialize<Study>(sg, SourceGenOnlyOptions);
        Assert.IsNotNull(roundtrip);
        Assert.AreEqual(study.StudyId, roundtrip.StudyId);
        Assert.AreEqual(study.AccessionNumber, roundtrip.AccessionNumber);
        Assert.AreEqual(study.Description, roundtrip.Description);
    }

    [TestMethod]
    public void All_WebSocket_Messages_Are_Registered()
    {
        var messageTypes = typeof(IWSMessage).Assembly.GetExportedTypes()
            .Where(t => t.IsClass && !t.IsAbstract && t.IsAssignableTo(typeof(IWSMessage)))
            .ToList();

        Assert.IsNotEmpty(messageTypes);
        foreach (var type in messageTypes)
        {
            Assert.IsTrue(WSMessageSerializer.BuiltInMessageTypes.TryGetValue(type.ToString(), out var registered), $"{type} is not registered in {nameof(WSMessageSerializer.BuiltInMessageTypes)}");
            Assert.AreEqual(type, registered);
            Assert.IsNotNull(VidiViewJsonContext.Default.GetTypeInfo(type), $"{type} is missing in {nameof(VidiViewJsonContext)}");
        }
    }

    [TestMethod]
    public void All_Exceptions_With_Message_Constructor_Are_Registered()
    {
        var exceptionTypes = typeof(VidiViewException).Assembly.GetExportedTypes()
            .Where(t => t.IsClass && !t.IsAbstract && t.IsSubclassOf(typeof(VidiViewException)))
            .Where(t => t.GetCustomAttribute<ObsoleteAttribute>()?.IsError != true)
            .Where(t => t.GetConstructor(new[] { typeof(string) }) != null)
            .ToList();

        Assert.IsNotEmpty(exceptionTypes);
        foreach (var type in exceptionTypes)
        {
            Assert.IsTrue(VidiViewException.KnownExceptions.TryGetValue(type.Name, out var factory), $"{type.Name} is not registered in {nameof(VidiViewException.KnownExceptions)}");

            var exc = factory("message");
            Assert.AreEqual(type, exc.GetType());
            Assert.AreEqual("message", exc.Message);
        }
    }

    [TestMethod]
    public void Factory_Resolves_Exception_Case_Insensitive()
    {
        var problem = new ProblemDetails
        {
            Type = ProblemDetails.VidiViewExceptionUri + "e1738_studynotfoundexception",
            Detail = "Not found",
            ErrorCode = "1738",
        };

        var exc = VidiViewException.Factory(System.Net.HttpStatusCode.NotFound, problem, new Uri("https://localhost/api"));

        var typed = Assert.IsInstanceOfType<E1738_StudyNotFoundException>(exc);
        Assert.AreEqual("Not found", typed.Message);
        Assert.AreEqual(1738, typed.ErrorCode);
        Assert.AreEqual(System.Net.HttpStatusCode.NotFound, typed.HttpStatusCode);
        Assert.AreSame(problem, typed.Problem);
        Assert.AreEqual(new Uri("https://localhost/api"), typed.RequestedUri);
        Assert.IsTrue(typed.ThrownServerSide);
    }
}
