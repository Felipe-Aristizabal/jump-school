using System;
using System.Collections.Generic;

namespace RLPlatform.Model
{
    /// <summary>
    /// The trained policies the game can run, by id (SessionSettings.Policy). Model and View see only ids;
    /// the Controller implements it because it owns the model assets and the inference runtime.
    /// </summary>
    public interface IPolicyCatalog
    {
        IReadOnlyList<string> Ids { get; }
    }

    /// <summary>Where the active catalog is registered at startup (by the Controller), so menus can list policies without depending on it.</summary>
    public static class PolicyCatalogs
    {
        private sealed class Empty : IPolicyCatalog
        {
            public IReadOnlyList<string> Ids => Array.Empty<string>();
        }

        public static IPolicyCatalog Current { get; set; } = new Empty();
    }
}
