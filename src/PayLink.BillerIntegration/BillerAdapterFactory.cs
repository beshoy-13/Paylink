namespace PayLink.BillerIntegration;

public sealed class BillerAdapterFactory : IBillerAdapterFactory
{
    private readonly Dictionary<string, IBillerAdapter> _adapters = new(StringComparer.OrdinalIgnoreCase);

    public BillerAdapterFactory(IEnumerable<IBillerAdapter> adapters)
    {
        foreach (IBillerAdapter adapter in adapters)
        {
            if (!_adapters.TryAdd(adapter.BillerCode, adapter))
            {
                throw new InvalidOperationException($"More than one adapter is registered for biller '{adapter.BillerCode}'.");
            }
        }
    }

    public IBillerAdapter Create(string billerCode) =>
        _adapters.TryGetValue(billerCode, out IBillerAdapter? adapter)
            ? adapter
            : throw new InvalidOperationException($"No adapter is registered for biller '{billerCode}'.");
}