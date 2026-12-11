namespace PayLink.BillerIntegration;

public interface IBillerAdapterFactory
{
    IBillerAdapter Create(string billerCode);
}