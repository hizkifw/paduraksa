using Microsoft.AspNetCore.Http;

using Yarp.ReverseProxy.LoadBalancing;
using Yarp.ReverseProxy.Model;

namespace Paduraksa.Proxy.Yarp;

/// <summary>YARP's FirstAlphabetical orders by destination ID. Our IDs are opaque, so compare the configured addresses.</summary>
internal sealed class FirstAddressPolicy : ILoadBalancingPolicy
{
    internal const string PolicyName = "Paduraksa.FirstAddress";

    public string Name => PolicyName;

    public DestinationState? PickDestination(HttpContext context, ClusterState cluster, IReadOnlyList<DestinationState> availableDestinations)
    {
        if (availableDestinations.Count == 0)
        {
            return null;
        }

        var first = availableDestinations[0];
        for (var i = 1; i < availableDestinations.Count; i++)
        {
            var candidate = availableDestinations[i];
            var order = string.CompareOrdinal(candidate.Model.Config.Address, first.Model.Config.Address);
            if (order < 0 || (order == 0 && string.CompareOrdinal(candidate.DestinationId, first.DestinationId) < 0))
            {
                first = candidate;
            }
        }

        return first;
    }
}
