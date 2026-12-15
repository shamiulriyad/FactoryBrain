using BunonBrain.Application.Access;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Rag;

/// <summary>
/// Which company's knowledge a question searches, or a new Knowledge document
/// belongs to. Each company has its own store in the Python RAG service; null
/// means BunonBrain's shared library, which every company's questions search too.
/// </summary>
public static class KnowledgeScope
{
    /// <summary>
    /// The chosen company (when the caller reaches it), else the caller's only
    /// company. With no choice, a platform administrator gets the shared library
    /// (null), and so does a question from someone with no company. A document
    /// from someone who isn't a platform administrator always needs a company:
    /// it must never land in the library every company reads.
    /// </summary>
    /// <exception cref="KnowledgeScopeException">The company is out of reach (404) or must be chosen (400).</exception>
    public static async Task<Guid?> ResolveAsync(BunonBrainDbContext db, AccessContext caller, Guid? wanted, bool forDocument, CancellationToken ct)
    {
        if (wanted is { } id)
        {
            var exists = OpsScope.CanReach(caller, id) && await db.Factories.AsNoTracking().AnyAsync(f => f.Id == id, ct);
            return exists ? id : throw new KnowledgeScopeException(404, "factory_not_found", "That company was not found.");
        }
        if (caller.IsPlatform) return null;
        return caller.FactoryIds.Count switch
        {
            1 => caller.FactoryIds.First(),
            0 when !forDocument => null,
            0 => throw new KnowledgeScopeException(400, "factory_required", "Your account has no company, so there is nowhere to keep this document."),
            _ => throw new KnowledgeScopeException(400, "factory_required", "Choose the company (factoryId) this is for."),
        };
    }
}

/// <summary>A company choice that can't be used: <c>Status</c> is the HTTP status, <c>Code</c> a stable error code.</summary>
public sealed class KnowledgeScopeException : Exception
{
    public int Status { get; }
    public string Code { get; }
    public KnowledgeScopeException(int status, string code, string message) : base(message) { Status = status; Code = code; }
}
