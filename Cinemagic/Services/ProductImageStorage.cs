namespace Cinemagic.Services;

/// Salveaza imaginile urcate din admin in wwwroot/images/uploads.
/// Verifica extensia, marimea si primii octeti ai fisierului (nu ne bazam doar pe extensie).
public class ProductImageStorage(IWebHostEnvironment env)
{
    public const long MaxBytes = 2 * 1024 * 1024; // 2 MB
    private const string UploadFolder = "images/uploads";

    private static readonly string[] AllowedExtensions = [".jpg", ".jpeg", ".png", ".webp"];

    /// Returneaza un mesaj de eroare sau null daca fisierul e acceptat.
    public static string? Validate(IFormFile file)
    {
        if (file.Length == 0) return "The image file is empty.";
        if (file.Length > MaxBytes) return "The image must be at most 2 MB.";

        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!AllowedExtensions.Contains(ext)) return "Only JPG, PNG or WEBP images are accepted.";

        using var stream = file.OpenReadStream();
        var header = new byte[12];
        var read = stream.Read(header, 0, header.Length);
        return HasImageSignature(header.AsSpan(0, read)) ? null : "The file is not a valid image.";
    }

    public static bool HasImageSignature(ReadOnlySpan<byte> h)
    {
        bool jpg = h.Length >= 3 && h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF;
        bool png = h.Length >= 8 && h[0] == 0x89 && h[1] == 0x50 && h[2] == 0x4E && h[3] == 0x47
                   && h[4] == 0x0D && h[5] == 0x0A && h[6] == 0x1A && h[7] == 0x0A;
        bool webp = h.Length >= 12 && h[0] == 'R' && h[1] == 'I' && h[2] == 'F' && h[3] == 'F'
                    && h[8] == 'W' && h[9] == 'E' && h[10] == 'B' && h[11] == 'P';
        return jpg || png || webp;
    }

    /// Salveaza fisierul cu un nume generat (GUID) si intoarce URL-ul relativ.
    public async Task<string> SaveAsync(IFormFile file, CancellationToken ct = default)
    {
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        var folder = Path.Combine(env.WebRootPath, UploadFolder);
        Directory.CreateDirectory(folder);

        var fileName = $"{Guid.NewGuid():N}{ext}";
        await using (var target = File.Create(Path.Combine(folder, fileName)))
        {
            await file.CopyToAsync(target, ct);
        }
        return $"/{UploadFolder}/{fileName}";
    }

    /// Sterge doar imaginile urcate de noi (nu si pe cele din seed).
    public void DeleteIfUploaded(string? imageUrl)
    {
        if (string.IsNullOrWhiteSpace(imageUrl) || !imageUrl.StartsWith($"/{UploadFolder}/")) return;

        var fileName = Path.GetFileName(imageUrl);
        var path = Path.Combine(env.WebRootPath, UploadFolder, fileName);
        if (File.Exists(path)) File.Delete(path);
    }
}