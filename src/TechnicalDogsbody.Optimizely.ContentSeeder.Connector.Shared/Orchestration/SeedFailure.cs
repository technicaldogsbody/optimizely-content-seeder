using System.Reflection;
using System.Text;
using TechnicalDogsbody.Optimizely.ContentSeeder.Definitions;

namespace TechnicalDogsbody.Optimizely.ContentSeeder.Orchestration;

/// <summary>
/// A seed failure that names the item in the seed definition that caused it, and where that item is declared in source.
/// The original exception is kept as the inner exception.
/// </summary>
internal sealed class SeedFailedException(string message, Exception inner) : InvalidOperationException(message, inner);

/// <summary>
/// Wraps an exception from seeding one item with what it needs to be fixed: which item, in which definition, on which
/// line of the definition's source, and, where it can be worked out, which property is at fault.
/// </summary>
internal static class SeedFailure
{
    /// <summary>
    /// Runs <paramref name="work"/> and rethrows any failure as a <see cref="SeedFailedException"/> that names
    /// <paramref name="subject"/> and <paramref name="source"/>. Cancellation and an already-wrapped failure pass through.
    /// </summary>
    internal static async Task<T> RunAsync<T>(
        string subject,
        string seedDefinitionId,
        SourceLocation source,
        Type contentType,
        Func<Action<object>, Task<T>> work)
    {
        object? content = null;
        try
        {
            return await work(created => content = created).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not SeedFailedException)
        {
            throw Describe(subject, seedDefinitionId, source, contentType, content, ex);
        }
    }

    /// <summary>Runs <paramref name="work"/> with the same wrapping as <see cref="RunAsync{T}"/>.</summary>
    internal static Task RunAsync(string subject, string seedDefinitionId, SourceLocation source, Type contentType, Func<Task> work)
        => RunAsync<bool>(subject, seedDefinitionId, source, contentType, async _ =>
        {
            await work().ConfigureAwait(false);
            return true;
        });

    /// <summary>Runs synchronous <paramref name="work"/> with the same wrapping as <see cref="RunAsync{T}"/>.</summary>
    internal static void Run(string subject, string seedDefinitionId, SourceLocation source, Type contentType, Action work)
    {
        try
        {
            work();
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not SeedFailedException)
        {
            throw Describe(subject, seedDefinitionId, source, contentType, null, ex);
        }
    }

    internal static SeedFailedException Describe(
        string subject,
        string seedDefinitionId,
        SourceLocation source,
        Type contentType,
        object? content,
        Exception ex)
    {
        var message = new StringBuilder()
            .Append(subject).Append(" in seed definition '").Append(seedDefinitionId).AppendLine("' failed.");

        message.Append("Declared at: ").AppendLine(source.IsKnown ? source.ToString() : "unknown (not captured by the seed definition)");

        var root = ex;
        while (root.InnerException is not null)
            root = root.InnerException;
        message.Append("Cause: ").Append(root.GetType().Name).Append(": ").Append(root.Message);

        if (root is InvalidCastException && content is not null && FindUnreadableProperty(contentType, content) is { } property)
        {
            message.AppendLine().Append("Property '").Append(property.Name).Append("' is declared as ").Append(FriendlyName(property.PropertyType))
                .Append(" but holds a value of another type. Check what the seed definition (imageSizes, videos, configure) or a generator rule ")
                .Append("assigns to it, and that the property's declared type matches its backing type.");
        }

        return new SeedFailedException(message.ToString(), ex);
    }

    // Reading a property back is what throws the cast error during validation, so reading each one finds the culprit.
    private static PropertyInfo? FindUnreadableProperty(Type contentType, object content)
    {
        foreach (var property in contentType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.CanRead || property.GetIndexParameters().Length > 0)
                continue;

            try
            {
                property.GetValue(content);
            }
            catch (TargetInvocationException e) when (e.InnerException is InvalidCastException)
            {
                return property;
            }
            catch
            {
                // Another kind of failure is not the one being diagnosed.
            }
        }

        return null;
    }

    private static string FriendlyName(Type type) => type.IsGenericType
        ? $"{type.Name[..type.Name.IndexOf('`')]}<{string.Join(", ", type.GetGenericArguments().Select(FriendlyName))}>"
        : type.Name;
}
