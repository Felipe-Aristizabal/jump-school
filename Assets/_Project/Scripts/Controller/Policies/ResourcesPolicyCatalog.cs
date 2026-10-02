using System.Collections.Generic;
using System.Linq;
using RLPlatform.Model;
using Unity.InferenceEngine;
using UnityEngine;

namespace RLPlatform.Controller.Policies
{
    /// <summary>A policy catalog that can also hand out the model asset behind an id.</summary>
    public interface IPolicySource : IPolicyCatalog
    {
        /// <returns>The model, or null for an empty or unknown id.</returns>
        ModelAsset Find(string id);
    }

    /// <summary>
    /// Every ONNX under a Resources/Policies folder, keyed by asset name (`PlayerPolicy_Gen_v1`).
    /// Adding a policy = dropping a versioned .onnx there; no code or scene changes.
    /// </summary>
    public sealed class ResourcesPolicyCatalog : IPolicySource
    {
        public const string Folder = "Policies";
        private readonly Dictionary<string, ModelAsset> _models;

        public ResourcesPolicyCatalog() =>
            _models = Resources.LoadAll<ModelAsset>(Folder).ToDictionary(m => m.name); // ponytail: loads all up front, ~100 KB each; lazy-load if the catalog grows large

        public IReadOnlyList<string> Ids => _models.Keys.OrderBy(k => k).ToList();

        public ModelAsset Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (_models.TryGetValue(id, out var model)) return model;
            Debug.LogWarning($"[policy] '{id}' is not in Resources/{Folder}; agents fall back to the keyboard heuristic");
            return null;
        }

        private static ResourcesPolicyCatalog _shared;

        /// <summary>The one catalog the game uses, created on first use and registered for the menus.</summary>
        public static ResourcesPolicyCatalog Shared => _shared ??= new ResourcesPolicyCatalog();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register() => PolicyCatalogs.Current = Shared;
    }
}
