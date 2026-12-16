using Microsoft.Extensions.Logging;
using ReceiptVault.Core.Interfaces;
using ReceiptVault.Core.Services;

namespace ReceiptVault.Ingestion;

/// <summary>
/// Drains the enrichment queue: for each pending document, ask the local LLM
/// (truncated prompt text — full text stays in FTS5), cross-check via
/// <see cref="EnrichmentMerger"/>, and store the merged fields.
/// Ollama down → the row stays pending for the next drain (max attempts, then failed).
/// Documents are filed by regex extraction first, so AI availability never blocks ingestion.
/// </summary>
public sealed class EnrichmentProcessor(
    IDocumentStore store,
    IAiExtractionService ai,
    ILogger<EnrichmentProcessor> logger,
    RecurringProcessor? recurring = null) : IDisposable
{
    public const int MaxAttempts = 5;

    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Process up to <paramref name="limit"/> queued documents. Returns how many were enriched.</summary>
    public async Task<int> ProcessPendingAsync(int limit = 20, CancellationToken cancellationToken = default)
    {
        if (!await _gate.WaitAsync(TimeSpan.Zero, cancellationToken)) return 0; // a drain is already running

        try
        {
            var enriched = 0;
            foreach (var id in store.GetPendingEnrichmentIds(limit))
            {
                cancellationToken.ThrowIfCancellationRequested();

                var doc = store.GetById(id);
                if (doc is null)
                {
                    store.FailEnrichment(id, exhausted: true);
                    continue;
                }

                var aiResult = await ai.TryExtractAsync(TextTruncator.ForLlm(doc.RawOcrText), cancellationToken);
                if (aiResult is null)
                {
                    var exhausted = store.GetEnrichmentAttempts(id) + 1 >= MaxAttempts;
                    store.FailEnrichment(id, exhausted);
                    logger.LogWarning(
                        "Enrichment unavailable for document {Id} ({State}); {Next}",
                        id,
                        exhausted ? "attempts exhausted" : "still pending",
                        exhausted ? "will not retry automatically" : "retry on next drain");
                    continue;
                }

                var merged = EnrichmentMerger.Merge(doc, aiResult);
                store.UpdateDocumentFields(id, merged);
                store.CompleteEnrichment(id);
                enriched++;
                logger.LogInformation(
                    "Enriched document {Id}: vendor={Vendor} total={Total} flags={Flags}",
                    id, merged.Vendor, merged.TotalAmount, merged.ReviewFlags ?? "-");

                // Sprint 3: subscription/bill invoices now feed the recurring engine.
                if (recurring is not null)
                {
                    var enrichedDoc = store.GetById(id);
                    var applied = enrichedDoc is null ? null : recurring.ApplyDocument(enrichedDoc);
                    if (applied is not null)
                        logger.LogInformation("Recurring: {Message}", applied.Message);
                }
            }
            return enriched;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Fire-and-forget drain (used right after filing and on a timer). Never throws to the caller.</summary>
    public void TriggerBackgroundDrain()
    {
        _ = Task.Run(async () =>
        {
            try { await ProcessPendingAsync(); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { logger.LogWarning(ex, "Background enrichment drain failed"); }
        });
    }

    public void Dispose() => _gate.Dispose();
}
