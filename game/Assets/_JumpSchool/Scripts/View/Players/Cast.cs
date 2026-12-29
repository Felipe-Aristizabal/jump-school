using System;
using System.Collections.Generic;
using System.Linq;
using JumpSchool.Model;
using UnityEngine;

namespace JumpSchool.View
{
    /// <summary>How one character looks. Its name and its story are texts with the keys `name.id` and `story.id`.</summary>
    [Serializable]
    public class CharacterLook
    {
        public string Id;
        public Sprite Idle;
        public Sprite Step;
    }

    /// <summary>All characters: the player and the six pupils.</summary>
    [CreateAssetMenu(menuName = "Jump School/Cast", fileName = "Cast")]
    public class Cast : ScriptableObject
    {
        [SerializeField] private CharacterLook _you;
        [SerializeField] private CharacterLook[] _pupils;

        public CharacterLook You => _you;
        public IReadOnlyList<CharacterLook> Pupils => _pupils;

        /// <returns>The look of this player. A player without a pupil (a person, the bot, an agent in training) looks like the person.</returns>
        public CharacterLook Of(EpisodeManager.Player player) => Of(player?.Pupil);

        public CharacterLook Of(string pupil) => _pupils.FirstOrDefault(look => look.Id == pupil) ?? _you;
    }
}
