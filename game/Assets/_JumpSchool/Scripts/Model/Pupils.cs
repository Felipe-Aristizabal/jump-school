using System.Collections.Generic;

namespace JumpSchool.Model
{
    /// <summary>
    /// The six pupils. Each one is a network that practised with one method of the study, and its name is the name of that method.
    /// The network files have the same names, so a pupil needs no other wiring.
    /// </summary>
    public static class Pupils
    {
        public const string Opponent = "opponent";

        public static readonly IReadOnlyList<string> All = new[]
        {
            "one_level", "few_levels", "random_levels", "rising_difficulty", "learnable_levels", Opponent,
        };
    }
}
