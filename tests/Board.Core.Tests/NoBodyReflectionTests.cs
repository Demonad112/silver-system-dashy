using System.Reflection;
using Board.Core.Events;
using Pointer = Board.Core.Events.Pointer;

namespace Board.Core.Tests;

/// <summary>Hard rule: events never carry message bodies or attachments.</summary>
public class NoBodyReflectionTests
{
    private static readonly string[] Forbidden =
    [
        "body", "content", "html", "text", "preview", "snippet", "attachment", "payload", "raw", "mime", "eml",
    ];

    private static IEnumerable<Type> EventModelTypes() =>
        typeof(Event).Assembly.GetTypes().Where(t => t.Namespace == typeof(Event).Namespace);

    [Fact]
    public void EventModelTypes_AreFound()
    {
        Assert.Contains(typeof(Event), EventModelTypes());
        Assert.Contains(typeof(Pointer), EventModelTypes());
    }

    [Fact]
    public void EventModel_HasNoBodyOrAttachmentMembers()
    {
        var offenders = new List<string>();
        foreach (var type in EventModelTypes())
        {
            foreach (var member in type.GetMembers(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (member is not (PropertyInfo or FieldInfo))
                {
                    continue;
                }

                if (Forbidden.Any(f => member.Name.Contains(f, StringComparison.OrdinalIgnoreCase)))
                {
                    offenders.Add($"{type.Name}.{member.Name}");
                }
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void EventModel_HasNoByteArrayOrStreamMembers()
    {
        var offenders = typeof(Event).Assembly.GetTypes()
            .Where(t => t.Namespace == typeof(Event).Namespace)
            .SelectMany(t => t.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            .Where(p => p.PropertyType == typeof(byte[]) || typeof(Stream).IsAssignableFrom(p.PropertyType))
            .Select(p => $"{p.DeclaringType!.Name}.{p.Name}");

        Assert.Empty(offenders);
    }

    [Fact]
    public void Event_Subject_IsTheOnlyFreeText()
    {
        var strings = typeof(Event).GetProperties().Where(p => p.PropertyType == typeof(string)).Select(p => p.Name).ToHashSet();
        Assert.Equal(new HashSet<string> { "Id", "ClientId", "DeviceKey", "Subject", "SenderHash" }, strings);
    }

    [Fact]
    public void Pointer_EventId_IsDeterministicAndSourceScoped()
    {
        var p = new Pointer("graph-msg", "abc");
        Assert.Equal(p.EventId(Source.Mail), p.EventId(Source.Mail));
        Assert.NotEqual(p.EventId(Source.Mail), p.EventId(Source.Datto));
        Assert.Equal(32, p.EventId(Source.Mail).Length);
    }
}
