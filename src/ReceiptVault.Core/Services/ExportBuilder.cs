using System.Globalization;
using System.IO.Compression;
using System.Text;
using ReceiptVault.Core.Models;

namespace ReceiptVault.Core.Services;

/// <summary>Result of building a ZIP export: archive bytes + how many files were missing on disk.</summary>
public sealed record ExportArchiveResult(byte[] ZipBytes, int IncludedFiles, int MissingFiles);

/// <summary>
/// Tax/expense export builders (Sprint 6): RFC4180 CSV of document metadata and a ZIP bundle
/// (files under their vault-relative paths + <c>export-manifest.csv</c>). Pure functions over
/// document records + a file-read callback, so they're fully testable headless.
/// </summary>
public static class ExportBuilder
{
    public const string ManifestFileName = "export-manifest.csv";

    public static string BuildCsv(IReadOnlyList<DocumentRecord> documents)
    {
        var builder = new StringBuilder();
        builder.AppendLine(
            "id,vendor,purchase_date,total_amount,currency,category,doc_type,billing_cycle," +
            "items_summary,warranty_expires,return_expires,needs_review,source_type,relative_path,file_hash");

        foreach (var doc in documents)
        {
            var fields = new[]
            {
                doc.Id.ToString(CultureInfo.InvariantCulture),
                doc.Vendor,
                FormatDate(doc.PurchaseDate),
                doc.TotalAmount?.ToString("0.00", CultureInfo.InvariantCulture) ?? string.Empty,
                doc.Currency,
                doc.Category ?? string.Empty,
                doc.DocType ?? string.Empty,
                doc.BillingCycle ?? string.Empty,
                doc.ItemsSummary ?? string.Empty,
                FormatDate(doc.WarrantyExpires),
                FormatDate(doc.ReturnExpires),
                doc.NeedsReview ? "1" : "0",
                doc.SourceType,
                doc.RelativePath,
                doc.FileHash,
            };
            builder.AppendLine(string.Join(",", fields.Select(EscapeCsv)));
        }

        return builder.ToString();
    }

    public static ExportArchiveResult BuildZip(
        IReadOnlyList<DocumentRecord> documents,
        Func<string, byte[]?> readVaultFile)
    {
        using var stream = new MemoryStream();
        var included = 0;
        var missing = 0;

        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var manifest = archive.CreateEntry(ManifestFileName);
            using (var writer = new StreamWriter(manifest.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
                writer.Write(BuildCsv(documents));

            foreach (var doc in documents)
            {
                var bytes = readVaultFile(doc.RelativePath);
                if (bytes is null)
                {
                    missing++;
                    continue;
                }

                // ZipArchive entry names always use forward slashes.
                var entry = archive.CreateEntry(doc.RelativePath.Replace('\\', '/'));
                using var entryStream = entry.Open();
                entryStream.Write(bytes, 0, bytes.Length);
                included++;
            }
        }

        return new ExportArchiveResult(stream.ToArray(), included, missing);
    }

    private static string FormatDate(DateOnly? date) =>
        date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;

    private static string EscapeCsv(string value)
    {
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        return value;
    }
}
