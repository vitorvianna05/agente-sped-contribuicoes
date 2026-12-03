namespace Api.Agente.Domain;

/// <summary>Perfil de leiaute aprovado/configurado: COD_VER + vigência → contexto documental da RAG, fonte e aprovação.</summary>
internal sealed record LayoutApplicability(string Code, DateOnly From, DateOnly Through, string DocumentType,
    string KnowledgeLayoutVersion, string SourceReference, string ApprovalReference)
{
    public bool IsDefined => !string.IsNullOrWhiteSpace(Code) && Code.Length == 3 && Code.All(char.IsAsciiDigit) &&
        From.Year >= 2020 && Through.Year <= 2026 && From <= Through &&
        !new[] { DocumentType, KnowledgeLayoutVersion, SourceReference, ApprovalReference }.Any(string.IsNullOrWhiteSpace);

    public bool Overlaps(LayoutApplicability other) => Code == other.Code && other.From <= Through && From <= other.Through;
}
