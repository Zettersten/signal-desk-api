using System.ComponentModel.DataAnnotations;

namespace SignalDesk.Api.Data;

public sealed class ArticleImageRow
{
    [Key] public string DocumentId { get; set; } = "";
    public DocumentRow Document { get; set; } = null!;
    public string SourceUrl { get; set; } = "";
    public string ImageJson { get; set; } = "";
    public byte[] Jpeg { get; set; } = [];
}
