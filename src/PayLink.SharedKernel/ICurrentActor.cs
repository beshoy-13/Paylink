namespace PayLink.SharedKernel;

public interface ICurrentActor
{
    Guid? ActorAccountId { get; }
}