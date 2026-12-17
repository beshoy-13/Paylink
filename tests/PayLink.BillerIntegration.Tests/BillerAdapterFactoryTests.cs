using PayLink.SharedKernel;

namespace PayLink.BillerIntegration.Tests;

public class BillerAdapterFactoryTests
{
    [Fact]
    public void Create_KnownCode_ReturnsMatchingAdapter()
    {
        FakeAdapter electro = new("ELECTROCO");
        FakeAdapter aqua = new("AQUACO");
        BillerAdapterFactory factory = new([electro, aqua]);

        IBillerAdapter adapter = factory.Create("AQUACO");

        Assert.Same(aqua, adapter);
    }

    [Fact]
    public void Create_CodeInDifferentCase_ReturnsMatchingAdapter()
    {
        FakeAdapter electro = new("ELECTROCO");
        BillerAdapterFactory factory = new([electro]);

        IBillerAdapter adapter = factory.Create("electroco");

        Assert.Same(electro, adapter);
    }

    [Fact]
    public void Create_UnknownCode_Throws()
    {
        BillerAdapterFactory factory = new([new FakeAdapter("ELECTROCO")]);

        Assert.Throws<InvalidOperationException>(() => factory.Create("NOPE"));
    }

    [Fact]
    public void Constructor_TwoAdaptersWithSameCode_Throws()
    {
        Assert.Throws<InvalidOperationException>(() =>
            new BillerAdapterFactory([new FakeAdapter("ELECTROCO"), new FakeAdapter("electroco")]));
    }

    private sealed class FakeAdapter(string billerCode) : IBillerAdapter
    {
        public string BillerCode => billerCode;

        public Task<BillInquiryResult> InquireAsync(BillInquiryRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<BillerPaymentResult> PayAsync(BillerPaymentRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<BillerPaymentResult> GetStatusAsync(string paymentReference, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}