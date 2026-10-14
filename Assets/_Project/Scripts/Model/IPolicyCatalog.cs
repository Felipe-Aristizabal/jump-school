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

    /// <summary>
    /// Which policy an RL agent runs when the session names one that may not be installed. A missing id never means the keyboard:
    /// it falls back to the role's default, then the mode's default, and finally (null) to the scripted brain.
    /// Only an explicit empty id in Lab ("None (keyboard)" in the Lab dropdown) hands the agents to the keyboard.
    /// </summary>
    public static class PolicyFallback
    {
        /// <param name="requested">The id the session asks for ("" = none).</param>
        /// <param name="emptyMeansKeyboard">True only for the protagonist policy in Lab: "" is then the documented keyboard heuristic.</param>
        /// <param name="fallbacks">Tried in order when <paramref name="requested"/> is missing.</param>
        /// <returns>The installed id to run; "" for the keyboard heuristic; null when nothing is installed (use the scripted brain).</returns>
        public static string Resolve(IPolicyCatalog catalog, string requested, bool emptyMeansKeyboard, params string[] fallbacks)
        {
            if (string.IsNullOrEmpty(requested) && emptyMeansKeyboard) return "";
            if (!string.IsNullOrEmpty(requested) && Contains(catalog, requested)) return requested;
            foreach (var id in fallbacks)
                if (!string.IsNullOrEmpty(id) && Contains(catalog, id)) return id;
            return null;
        }

        private static bool Contains(IPolicyCatalog catalog, string id)
        {
            foreach (var known in catalog.Ids) if (known == id) return true;
            return false;
        }
    }
}
