using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace Slickline
{
	/// <summary>
	/// Runs the retro horror shader over the finished frame, as the last thing that happens to the
	/// world image.
	///
	/// This is hand-written rather than URP's own FullScreenPassRendererFeature because that feature
	/// does not work on the 2D renderer. It asks for an intermediate colour target through
	/// ScriptableRenderPass.requiresIntermediateTexture, which only UniversalRenderer reads -
	/// Renderer2D decides from the pass's declared inputs instead. On a 2D camera the feature
	/// therefore composites into a texture that is never presented: no error, no warning, no
	/// change on screen. It cost an hour to find, because everything reports success.
	///
	/// The two things that make this work on Renderer2D: ConfigureInput(Color), which is what makes
	/// the 2D renderer allocate the intermediate colour texture at all, and copying that texture
	/// before reading it - a pass cannot sample the target it is drawing into.
	/// </summary>
	[SupportedOnRenderer(typeof(Renderer2DData))]
	public class RetroHorrorFeature : ScriptableRendererFeature2D
	{
		[Tooltip("Material using Slickline/RetroHorrorFX. Every knob of the look lives on it.")]
		public Material PassMaterial;

		private RetroHorrorPass _pass;

		public override void Create()
		{
			_pass = new RetroHorrorPass();
		}

		public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
		{
			if (PassMaterial == null)
			{
				return;
			}

			CameraType cameraType = renderingData.cameraData.cameraType;
			// Material previews and reflection probes render through the same renderer and would
			// come back degraded, which makes the inspector look broken.
			if (cameraType == CameraType.Preview || cameraType == CameraType.Reflection)
			{
				return;
			}

			if (_pass == null)
			{
				Create();
			}

			_pass.renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing;
			_pass.renderPassEvent2D = RenderPassEvent2D.AfterRenderingPostProcessing;
			// Not a real input read - this is the flag Renderer2D uses to decide whether the frame
			// needs an intermediate colour texture. Without it the frame goes straight to the back
			// buffer and there is nothing for this pass to read or write.
			_pass.ConfigureInput(ScriptableRenderPassInput.Color);
			_pass.Setup(PassMaterial);

			renderer.EnqueuePass(_pass);
		}

		private class PassData
		{
			public Material Material;
			public TextureHandle Source;
			public TextureHandle Destination;
		}

		private class RetroHorrorPass : ScriptableRenderPass2D
		{
			private Material _material;

			public void Setup(Material material)
			{
				_material = material;
			}

			public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
			{
				UniversalResourceData resources = frameData.Get<UniversalResourceData>();
				TextureHandle target = resources.activeColorTexture;

				UniversalCameraData cameraInfo = frameData.Get<UniversalCameraData>();
				TextureHandle screen = resources.backBufferColor;

				// Already on the back buffer means there is no intermediate to read, and a pass
				// cannot sample the texture it draws into. ConfigureInput(Color) is what keeps this
				// from happening.
				if (_material == null || !target.IsValid() || !screen.IsValid()
					|| resources.isActiveTargetBackBuffer || !cameraInfo.resolveFinalTarget)
				{
					return;
				}

				// This pass *is* the final blit. Writing to the intermediate and letting URP copy it
				// out afterwards does not reach the screen on the 2D renderer, so the shader reads
				// the finished frame and writes the back buffer directly; telling the resource data
				// the active target is now the back buffer is what makes URP skip its own blit.
				using (IRasterRenderGraphBuilder builder =
					renderGraph.AddRasterRenderPass<PassData>("Retro Horror FX", out PassData passData))
				{
					passData.Material = _material;
					passData.Source = target;
					passData.Destination = screen;

					builder.UseTexture(target, AccessFlags.Read);
					builder.SetRenderAttachment(screen, 0, AccessFlags.Write);
					builder.AllowGlobalStateModification(true);
					builder.SetRenderFunc((PassData data, RasterGraphContext context) =>
					{
						// Taking over the final blit means taking over its Y flip. An intermediate
						// and the back buffer do not agree on where UV zero is on every graphics
						// API, and getting this wrong renders the whole world upside down under a
						// perfectly upright HUD - which is only visible on the real back buffer,
						// never in an off-screen capture.
						bool flipped = context.GetTextureUVOrigin(data.Source)
							!= context.GetTextureUVOrigin(data.Destination);
						Vector4 scaleBias = flipped
							? new Vector4(1f, -1f, 0f, 1f)
							: new Vector4(1f, 1f, 0f, 0f);

						Blitter.BlitTexture(context.cmd, data.Source, scaleBias, data.Material, 0);
					});
				}

				resources.SwitchActiveTexturesToBackbuffer();
			}
		}
	}
}
