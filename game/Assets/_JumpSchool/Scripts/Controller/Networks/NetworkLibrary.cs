using System.Collections.Generic;
using System.Linq;
using Unity.InferenceEngine;
using UnityEngine;

namespace JumpSchool.Controller.Networks
{
    /// <summary>Hands out trained networks by name.</summary>
    public interface INetworkLibrary
    {
        IReadOnlyList<string> Names { get; }

        /// <returns>The network, or null when no name is given or there is no network with this name.</returns>
        ModelAsset Find(string name);
    }

    /// <summary>Every .onnx file in a Resources/Networks folder. The name of the file is the name of the network, so a new one needs no code.</summary>
    public sealed class NetworkLibrary : INetworkLibrary
    {
        private const string Folder = "Networks";
        private static NetworkLibrary _shared;
        private readonly Dictionary<string, ModelAsset> _networks;

        public static NetworkLibrary Shared => _shared ??= new NetworkLibrary();

        // Statics survive in the editor when the game stops, but the loaded files do not.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Forget() => _shared = null;

        public IReadOnlyList<string> Names { get; }

        private NetworkLibrary()
        {
            _networks = Resources.LoadAll<ModelAsset>(Folder).ToDictionary(network => network.name);
            Names = _networks.Keys.OrderBy(name => name).ToList();
        }

        public ModelAsset Find(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (_networks.TryGetValue(name, out var network)) return network;
            Debug.LogError($"[network] There is no file '{name}.onnx' in Resources/{Folder}.");
            return null;
        }
    }
}
