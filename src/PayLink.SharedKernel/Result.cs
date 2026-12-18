namespace PayLink.SharedKernel;

public sealed record Error(string Code, string Message);

public class Result
{
    public bool IsSuccess { get; }
    public Error Error { get; }

    protected Result(bool isSuccess, Error error) => (IsSuccess, Error) = (isSuccess, error);

    public static Result Ok() => new(true, default!);
    public static Result Fail(string code, string message) => new(false, new Error(code, message));
    public static Result<T> Ok<T>(T value) => new(value);
    public static Result<T> Fail<T>(string code, string message) => new(new Error(code, message));
}

public sealed class Result<T> : Result
{
    public T Value { get; }

    internal Result(T value) : base(true, default!) => Value = value;
    internal Result(Error error) : base(false, error) => Value = default!;
}