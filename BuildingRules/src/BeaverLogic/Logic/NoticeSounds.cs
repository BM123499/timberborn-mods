using System.Collections.Generic;
using System.Linq;
using BeaverLogic.Core.Blocks;
using Timberborn.AutomationBuildings;
using Timberborn.CoreSound;
using Timberborn.SingletonSystem;
using Timberborn.SoundSystem;
using UnityEngine;

namespace BeaverLogic.Logic {

  /// <summary>
  /// Warning sounds: the game's speaker sounds (its built-in ones and the player's own files in the game's Sounds
  /// folder), played like the speaker plays them: everywhere through the interface mixer, or near the building
  /// through the environment mixer.
  /// </summary>
  public class NoticeSounds : IPostLoadableSingleton {
    private const int Priority = 5;
    /// <summary>A sound played once waits this long before it plays again on the same building (seconds).</summary>
    public const float OnceGap = 5f;
    /// <summary>No sound played once just after a load (every warning would start at the same time).</summary>
    private const float QuietAfterLoad = 3f;

    private readonly ISoundSystem _soundSystem;
    private readonly SpeakerSoundService _speakerSounds;
    private float _loadedAt = float.MaxValue;

    public NoticeSounds(ISoundSystem soundSystem, SpeakerSoundService speakerSounds) {
      _soundSystem = soundSystem;
      _speakerSounds = speakerSounds;
    }

    public void PostLoad() => _loadedAt = Time.unscaledTime;

    public IEnumerable<string> BuiltIn => _speakerSounds.BuiltInSounds;
    public IEnumerable<string> Custom => _speakerSounds.CustomSounds;

    public bool Exists(string id) => _speakerSounds.BuiltInSounds.Contains(id) || _speakerSounds.CustomSounds.Contains(id);

    /// <summary>The game's name for a built-in sound; a file name for the player's own.</summary>
    public string Name(string id) => _speakerSounds.BuiltInSounds.Contains(id) ? _speakerSounds.GetSoundDisplayName(id) : id;

    public bool Quiet => Time.unscaledTime - _loadedAt < QuietAfterLoad;

    public void Start(GameObject emitter, NoticeSound sound) {
      if (!emitter || !sound.Plays || !Exists(sound.Id)) {
        return;
      }
      _soundSystem.SetCustomMixer(emitter, sound.Id, sound.Near ? MixerNames.EnvironmentMixerNameKey : MixerNames.UIMixerNameKey);
      if (sound.Repeat) {
        if (sound.Near) {
          _soundSystem.LoopSingle3DSound(emitter, sound.Id, Priority);
        } else {
          _soundSystem.LoopSingle2DSound(emitter, sound.Id, Priority);
        }
      } else if (sound.Near) {
        _soundSystem.PlaySound3D(emitter, sound.Id, Priority);
      } else {
        _soundSystem.PlaySound2D(emitter, sound.Id, Priority);
      }
    }

    public void Stop(GameObject emitter, string id) {
      if (emitter && !string.IsNullOrEmpty(id)) {
        _soundSystem.StopSound(emitter, id);
      }
    }
  }
}
