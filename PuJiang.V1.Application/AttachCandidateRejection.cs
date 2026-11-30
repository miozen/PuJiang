namespace PuJiang.V1.Application;

// A candidate-specific rejection produced by the authoritative attach validation.
// Other failures remain distinct and must not be presented as a target rejection.
public static class AttachCandidateRejection
{
    private const string CodeKey = "PuJiang.AttachCandidateRejection";

    public static InvalidOperationException Create(string code, string message)
    {
        var error = new InvalidOperationException(message);
        error.Data[CodeKey] = code;
        return error;
    }

    public static string? Code(Exception error) => error.Data[CodeKey] as string;

    public static ArgumentException InvalidArgument(string code, string message)
    {
        var error = new ArgumentException(message);
        error.Data[CodeKey] = code;
        return error;
    }
}
