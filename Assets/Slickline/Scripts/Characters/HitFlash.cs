using System.Collections.Generic;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Flashes the character's sprites toward white when it takes damage. A SpriteRenderer tint
	/// can only multiply (darken), so this swaps the character's renderers onto the SpriteFlash
	/// shader and drives its _Flash parameter through a MaterialPropertyBlock - one shared
	/// material, no per-hit allocation.
	///
	/// Safe next to the lighting rig: characters are deliberately unlit (see the lighting notes
	/// in SlicklineSceneBuilder), so swapping them off Sprites/Default onto another unlit shader
	/// changes nothing about how the lamps read.
	///
	/// Polls health the same way SlicklinePlayer does (and for the same reason: the engine's
	/// OnHit doesn't fire for every damage path). Flash strength scales with the size of the hit,
	/// so a flamethrower tick is a flicker and a Charge crit is a full white pop.
	/// </summary>
	public class HitFlash : MonoBehaviour
	{
		[Tooltip("Seconds a full-strength flash takes to decay.")]
		public float Duration = 0.12f;

		[Tooltip("Damage (in HP) that produces a full-strength flash. Smaller hits flash proportionally less.")]
		public float FullFlashDamage = 10f;

		private static Material _flashMaterial;
		private static readonly int FlashProperty = Shader.PropertyToID("_Flash");

		private readonly List<SpriteRenderer> _renderers = new List<SpriteRenderer>(2);
		private MaterialPropertyBlock _block;
		private MoreMountains.TopDownEngine.Health _health;
		private float _lastHealth;
		private float _flash;
		private bool _initialized;

		private void Awake()
		{
			_block = new MaterialPropertyBlock();
			_health = GetComponent<MoreMountains.TopDownEngine.Health>();
		}

		private void Start()
		{
			// Renderer setup happens in Start: the model and base disc are children created by
			// the scene builder, and ShapeSprite assigns the disc's sprite in its own Awake.
			Material material = FlashMaterial();
			if (material == null)
			{
				return;
			}

			// The model hangs off the billboard pivot on this map (see BuildCharacter).
			CollectRenderer("Upright/Model", material);
			CollectRenderer("Model", material);
			CollectRenderer("Base", material);

			_lastHealth = _health != null ? _health.CurrentHealth : 0f;
			_initialized = _renderers.Count > 0;
		}

		private void CollectRenderer(string childPath, Material material)
		{
			Transform child = transform.Find(childPath);
			SpriteRenderer renderer = child != null ? child.GetComponent<SpriteRenderer>() : null;
			if (renderer == null)
			{
				return;
			}

			renderer.sharedMaterial = material;
			_renderers.Add(renderer);
		}

		private static Material FlashMaterial()
		{
			if (_flashMaterial != null)
			{
				return _flashMaterial;
			}

			Shader shader = Resources.Load<Shader>("Slickline_SpriteFlash");
			if (shader == null)
			{
				return null;
			}

			_flashMaterial = new Material(shader) { hideFlags = HideFlags.DontSave };
			return _flashMaterial;
		}

		private void Update()
		{
			if (!_initialized || _health == null)
			{
				return;
			}

			float current = _health.CurrentHealth;
			float lost = _lastHealth - current;
			_lastHealth = current;

			if (lost > 0.01f)
			{
				float strength = Mathf.Clamp01(lost / Mathf.Max(1f, FullFlashDamage));
				// A floor keeps chip damage visible; Max keeps a big hit's flash from being
				// reset downward by a tick that lands one frame later.
				_flash = Mathf.Max(_flash, Mathf.Lerp(0.35f, 1f, strength));
			}

			if (_flash <= 0f)
			{
				return;
			}

			_flash = Mathf.Max(0f, _flash - Time.deltaTime / Mathf.Max(0.01f, Duration));
			ApplyFlash(_flash);
		}

		private void ApplyFlash(float value)
		{
			for (int i = 0; i < _renderers.Count; i++)
			{
				SpriteRenderer renderer = _renderers[i];
				if (renderer == null)
				{
					continue;
				}

				renderer.GetPropertyBlock(_block);
				_block.SetFloat(FlashProperty, value);
				renderer.SetPropertyBlock(_block);
			}
		}
	}
}
