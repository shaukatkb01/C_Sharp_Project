using System.Globalization;
using System.Text;

namespace SupplyBranchWeb.Services.AI
{
    /// <summary>
    /// One validated attachment for the current chat turn (Phase 12). The bytes live only in memory
    /// for the single provider request; they are never written to disk, session or the database.
    /// </summary>
    public sealed class AiChatAttachment
    {
        /// <summary>Display-only file name, sanitized (no path, no control characters, length capped).</summary>
        public string FileName { get; init; } = "attachment";

        /// <summary>Canonical MIME type detected from the file bytes (never trusted from the browser).</summary>
        public string MimeType { get; init; } = string.Empty;

        /// <summary>"image", "audio" or "pdf".</summary>
        public string Kind { get; init; } = "image";

        public byte[] Data { get; init; } = Array.Empty<byte>();

        public int SizeBytes => Data.Length;
    }

    /// <summary>Hard limits for chat attachments. They keep a single request well under the Gemini inline-data request size.</summary>
    public static class AiAttachmentLimits
    {
        public const int MaxFilesPerMessage = 3;

        public const int MaxImageBytes = 4 * 1024 * 1024;

        public const int MaxAudioBytes = 8 * 1024 * 1024;

        public const int MaxPdfBytes = 8 * 1024 * 1024;

        public const int MaxTotalBytes = 12 * 1024 * 1024;

        /// <summary>Whole multipart request cap (raw bytes + form fields).</summary>
        public const long MaxRequestBytes = 16L * 1024 * 1024;

        public const int MaxFileNameLength = 80;

        /// <summary>Value for the file picker's accept attribute (browser hint only; the server sniffs the real type).</summary>
        public const string AcceptAttribute =
            "image/png,image/jpeg,image/webp,image/gif,audio/mpeg,audio/wav,audio/ogg,audio/flac,audio/mp4,audio/aac,audio/aiff,application/pdf";
    }

    public sealed class AiAttachmentReadResult
    {
        public bool Success { get; init; }

        /// <summary>Machine-readable failure category (attachment_type_not_allowed, attachment_too_large, ...). Empty on success.</summary>
        public string Category { get; init; } = string.Empty;

        public string Message { get; init; } = string.Empty;

        public IReadOnlyList<AiChatAttachment> Attachments { get; init; } = Array.Empty<AiChatAttachment>();

        public static AiAttachmentReadResult Ok(IReadOnlyList<AiChatAttachment> attachments) =>
            new() { Success = true, Attachments = attachments };

        public static AiAttachmentReadResult Fail(string category, string message) =>
            new() { Success = false, Category = category, Message = message };
    }

    /// <summary>
    /// Reads and validates image / audio / PDF uploads for the chat (Phase 12). The real type is detected
    /// from the file signature (magic bytes), not from the browser-supplied content type or extension.
    /// Allowed: PNG, JPEG, WEBP, GIF images; MP3, WAV, OGG, FLAC, M4A/MP4 audio, AAC, AIFF audio; PDF documents.
    /// </summary>
    public static class AiAttachmentReader
    {
        // The PDF header may legally appear anywhere in the first 1024 bytes, so the sniff window covers that.
        private const int HeadBytes = 1024;

        public static async Task<AiAttachmentReadResult> ReadAsync(IReadOnlyList<IFormFile>? files, CancellationToken cancellationToken = default)
        {
            if (files == null || files.Count == 0)
                return AiAttachmentReadResult.Ok(Array.Empty<AiChatAttachment>());

            if (files.Count > AiAttachmentLimits.MaxFilesPerMessage)
            {
                return AiAttachmentReadResult.Fail(
                    "too_many_attachments",
                    $"You can attach at most {AiAttachmentLimits.MaxFilesPerMessage} files per message.");
            }

            var attachments = new List<AiChatAttachment>(files.Count);
            long totalBytes = 0;

            foreach (IFormFile? file in files)
            {
                if (file == null) continue;

                string name = CleanFileName(file.FileName);
                if (file.Length <= 0)
                    return AiAttachmentReadResult.Fail("empty_attachment", $"The attached file \"{name}\" is empty.");

                byte[] head = new byte[HeadBytes];
                int headRead = 0;

                try
                {
                    await using Stream stream = file.OpenReadStream();

                    while (headRead < HeadBytes)
                    {
                        int read = await stream.ReadAsync(head.AsMemory(headRead, HeadBytes - headRead), cancellationToken);
                        if (read <= 0) break;
                        headRead += read;
                    }

                    (string Kind, string Mime)? detected = DetectMime(head, headRead);
                    if (detected == null)
                    {
                        return AiAttachmentReadResult.Fail(
                            "attachment_type_not_allowed",
                            $"\"{name}\" is not a supported image, audio or PDF file. Supported images: PNG, JPEG, WEBP, GIF. Supported audio: MP3, WAV, OGG, FLAC, M4A, AAC, AIFF. Supported documents: PDF.");
                    }

                    string kind = detected.Value.Kind;
                    string mime = detected.Value.Mime;
                    int perFileLimit = kind switch
                    {
                        "image" => AiAttachmentLimits.MaxImageBytes,
                        "pdf" => AiAttachmentLimits.MaxPdfBytes,
                        _ => AiAttachmentLimits.MaxAudioBytes
                    };

                    if (file.Length > perFileLimit)
                    {
                        return AiAttachmentReadResult.Fail(
                            "attachment_too_large",
                            BuildTooLargeMessage(kind, name, file.Length, perFileLimit));
                    }

                    using var buffer = new MemoryStream();
                    buffer.Write(head, 0, headRead);
                    byte[] chunk = new byte[81920];

                    while (true)
                    {
                        int read = await stream.ReadAsync(chunk.AsMemory(0, chunk.Length), cancellationToken);
                        if (read <= 0) break;

                        buffer.Write(chunk, 0, read);
                        if (buffer.Length > perFileLimit)
                        {
                            return AiAttachmentReadResult.Fail(
                                "attachment_too_large",
                                BuildTooLargeMessage(kind, name, Math.Max(file.Length, buffer.Length), perFileLimit));
                        }
                    }

                    if (buffer.Length == 0)
                        return AiAttachmentReadResult.Fail("empty_attachment", $"The attached file \"{name}\" is empty.");

                    totalBytes += buffer.Length;
                    if (totalBytes > AiAttachmentLimits.MaxTotalBytes)
                    {
                        return AiAttachmentReadResult.Fail(
                            "attachments_too_large",
                            $"The attachments are too large together. The total limit is {FormatMb(AiAttachmentLimits.MaxTotalBytes)} per message.");
                    }

                    attachments.Add(new AiChatAttachment
                    {
                        FileName = name,
                        Kind = kind,
                        MimeType = mime,
                        Data = buffer.ToArray()
                    });
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException)
                {
                    return AiAttachmentReadResult.Fail("attachment_unreadable", $"The attached file \"{name}\" could not be read. Please try again.");
                }
            }

            return AiAttachmentReadResult.Ok(attachments);
        }

        /// <summary>Display / history file name: base name only, no control characters, length capped.</summary>
        public static string CleanFileName(string? raw)
        {
            string baseName;
            try
            {
                baseName = Path.GetFileName((raw ?? string.Empty).Replace('\\', '/'));
            }
            catch (ArgumentException)
            {
                baseName = string.Empty;
            }

            var builder = new StringBuilder(baseName.Length);
            foreach (char c in baseName)
            {
                if (!char.IsControl(c)) builder.Append(c);
            }

            string name = builder.ToString().Trim();
            if (name.Length == 0) name = "attachment";
            if (name.Length > AiAttachmentLimits.MaxFileNameLength)
                name = name[..(AiAttachmentLimits.MaxFileNameLength - 1)].TrimEnd() + "…";

            return name;
        }

        /// <summary>Detects the real file kind from the leading bytes. Returns null for anything not allow-listed.</summary>
        internal static (string Kind, string Mime)? DetectMime(byte[] b, int n)
        {
            // PDF document: "%PDF-" header within the first 1024 bytes (the PDF spec allows leading bytes
            // before the header line; scanned / exported PDFs sometimes have them).
            int pdfScanEnd = Math.Min(n, 1024) - 5;
            for (int i = 0; i <= pdfScanEnd; i++)
            {
                if (b[i] == (byte)'%' && b[i + 1] == (byte)'P' && b[i + 2] == (byte)'D' && b[i + 3] == (byte)'F' && b[i + 4] == (byte)'-')
                    return ("pdf", "application/pdf");
            }

            // Images
            if (n >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 && b[4] == 0x0D && b[5] == 0x0A && b[6] == 0x1A && b[7] == 0x0A)
                return ("image", "image/png");

            if (n >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF)
                return ("image", "image/jpeg");

            if (n >= 6 && b[0] == (byte)'G' && b[1] == (byte)'I' && b[2] == (byte)'F' && b[3] == (byte)'8' && (b[4] == (byte)'7' || b[4] == (byte)'9') && b[5] == (byte)'a')
                return ("image", "image/gif");

            // RIFF containers: WEBP image vs WAVE audio
            if (n >= 12 && b[0] == (byte)'R' && b[1] == (byte)'I' && b[2] == (byte)'F' && b[3] == (byte)'F')
            {
                if (b[8] == (byte)'W' && b[9] == (byte)'E' && b[10] == (byte)'B' && b[11] == (byte)'P')
                    return ("image", "image/webp");
                if (b[8] == (byte)'W' && b[9] == (byte)'A' && b[10] == (byte)'V' && b[11] == (byte)'E')
                    return ("audio", "audio/wav");
            }

            // Audio containers: AIFF (FORM....AIFF) and AIFF-C (FORM....AIFC)
            if (n >= 12 && b[0] == (byte)'F' && b[1] == (byte)'O' && b[2] == (byte)'R' && b[3] == (byte)'M' &&
                b[8] == (byte)'A' && b[9] == (byte)'I' && b[10] == (byte)'F' &&
                (b[11] == (byte)'F' || b[11] == (byte)'C'))
                return ("audio", "audio/aiff");

            if (n >= 4 && b[0] == (byte)'O' && b[1] == (byte)'g' && b[2] == (byte)'g' && b[3] == (byte)'S')
                return ("audio", "audio/ogg");

            if (n >= 4 && b[0] == (byte)'f' && b[1] == (byte)'L' && b[2] == (byte)'a' && b[3] == (byte)'C')
                return ("audio", "audio/flac");

            if (n >= 3 && b[0] == (byte)'I' && b[1] == (byte)'D' && b[2] == (byte)'3')
                return ("audio", "audio/mpeg");

            // MPEG audio frame sync: ADTS AAC uses layer bits 00, MP3 uses layer bits other than 00.
            if (n >= 2 && b[0] == 0xFF && (b[1] & 0xE0) == 0xE0)
            {
                if ((b[1] & 0xF6) == 0xF0) return ("audio", "audio/aac");
                return ("audio", "audio/mpeg");
            }

            // ISO base media (M4A / MP4 audio): ....ftyp<brand>
            if (n >= 12 && b[4] == (byte)'f' && b[5] == (byte)'t' && b[6] == (byte)'y' && b[7] == (byte)'p')
            {
                string brand = Encoding.ASCII.GetString(b, 8, 4);
                if (brand is "M4A " or "M4B " or "M4P " or "F4A " or "mp42" or "mp41" or "isom" or "iso2")
                    return ("audio", "audio/mp4");
            }

            return null;
        }

        private static string BuildTooLargeMessage(string kind, string name, long sizeBytes, int limitBytes) =>
            kind switch
            {
                "image" => $"The image \"{name}\" is too large ({FormatMb(sizeBytes)}). Images can be at most {FormatMb(limitBytes)} each.",
                "pdf" => $"The PDF \"{name}\" is too large ({FormatMb(sizeBytes)}). PDF files can be at most {FormatMb(limitBytes)} each.",
                _ => $"The audio file \"{name}\" is too large ({FormatMb(sizeBytes)}). Audio files can be at most {FormatMb(limitBytes)} each."
            };

        private static string FormatMb(long bytes) =>
            (bytes / 1048576d).ToString("0.#", CultureInfo.InvariantCulture) + " MB";
    }
}
