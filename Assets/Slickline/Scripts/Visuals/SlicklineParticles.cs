using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Shared bits for the project's code-built particle systems: the two particle materials
	/// (additive for anything hot or glowing, alpha-blended for anything dark - dark additive is
	/// invisible by definition) and a base factory that applies the settings every system here
	/// shares. Individual effects configure their own modules on top.
	///
	/// Same philosophy as SlicklineShapes: no serialized assets, everything reviewable in code,
	/// generated once and cached.
	/// </summary>
	public static class SlicklineParticles
	{
		private static Material _additiveMaterial;
		private static Material _alphaMaterial;

		/// <summary>Additive soft-disc material: fire, embers, trails, anything that glows.</summary>
		public static Material AdditiveMaterial()
		{
			if (_additiveMaterial != null)
			{
				return _additiveMaterial;
			}

			Shader shader = Resources.Load<Shader>("Slickline_ParticleAdditive");
			if (shader == null)
			{
				// Fallback keeps particles visible (blended, not additive) if the shader is missing.
				shader = Shader.Find("Sprites/Default");
			}

			_additiveMaterial = new Material(shader) { hideFlags = HideFlags.DontSave };
			_additiveMaterial.mainTexture = SlicklineShapes.SoftDisc().texture;
			return _additiveMaterial;
		}

		/// <summary>Alpha-blended soft-disc material: oil droplets and anything darker than the ground.</summary>
		public static Material AlphaMaterial()
		{
			if (_alphaMaterial != null)
			{
				return _alphaMaterial;
			}

			// Sprites/Default ships in every build (it's in Always Included Shaders and every
			// SpriteRenderer in the scene uses it), so Shader.Find is safe here.
			_alphaMaterial = new Material(Shader.Find("Sprites/Default")) { hideFlags = HideFlags.DontSave };
			_alphaMaterial.mainTexture = SlicklineShapes.SoftDisc().texture;
			return _alphaMaterial;
		}

		/// <summary>
		/// A stopped, empty ParticleSystem in world simulation space with our material and sorting
		/// order. Emission is off; callers either Emit() manually or enable their own modules.
		/// </summary>
		public static ParticleSystem CreateSystem(string name, Transform parent, Material material,
			int sortingOrder, int maxParticles = 256)
		{
			GameObject go = new GameObject(name);
			go.transform.SetParent(parent, false);

			ParticleSystem system = go.AddComponent<ParticleSystem>();
			system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

			ParticleSystem.MainModule main = system.main;
			main.simulationSpace = ParticleSystemSimulationSpace.World;
			main.maxParticles = maxParticles;
			main.playOnAwake = false;
			main.loop = true;

			ParticleSystem.EmissionModule emission = system.emission;
			emission.enabled = false;

			ParticleSystem.ShapeModule shape = system.shape;
			shape.enabled = false;

			ParticleSystemRenderer renderer = go.GetComponent<ParticleSystemRenderer>();
			renderer.material = material;
			renderer.sortingOrder = sortingOrder;
			renderer.renderMode = ParticleSystemRenderMode.Billboard;

			system.Play();
			return system;
		}

		/// <summary>Two-key gradient with an alpha fade-out, the shape every effect here wants.</summary>
		public static ParticleSystem.MinMaxGradient FadeGradient(Color from, Color to,
			float fromAlpha = 1f, float midAlpha = 0.8f)
		{
			Gradient gradient = new Gradient();
			gradient.SetKeys(
				new[]
				{
					new GradientColorKey(from, 0f),
					new GradientColorKey(to, 0.6f),
					new GradientColorKey(to, 1f)
				},
				new[]
				{
					new GradientAlphaKey(fromAlpha, 0f),
					new GradientAlphaKey(midAlpha, 0.4f),
					new GradientAlphaKey(0f, 1f)
				});
			return new ParticleSystem.MinMaxGradient(gradient);
		}
	}
}
