using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Media.Books;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Writer;

namespace Prismedia.Infrastructure.Tests;

public sealed class BookFileMetadataReaderTests {
    [Fact]
    public async Task ReadAsyncCreditsEachSemicolonSeparatedPdfAuthor() {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.pdf");
        try {
            using (var builder = new PdfDocumentBuilder()) {
                builder.DocumentInformation.Author = "First Author; Second Author";
                builder.AddPage(PageSize.A4);
                await File.WriteAllBytesAsync(path, builder.Build());
            }

            var metadata = await new BookFileMetadataReader().ReadAsync(path, BookFormat.Pdf, CancellationToken.None);

            Assert.Equal(["First Author", "Second Author"], metadata!.Creators);
        } finally {
            File.Delete(path);
        }
    }
}
