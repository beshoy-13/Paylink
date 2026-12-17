//da skeleton aashan el tests yt3mlha compile
namespace PayLink.BillerIntegration;

public sealed class BillerAdapterFactory(IEnumerable<IBillerAdapter> adapters) : IBillerAdapterFactory
{
    public IBillerAdapter Create(string billerCode)
    {
        throw new NotImplementedException();
    }
}