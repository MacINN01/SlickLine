using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// The Hunter's torch: a cone drawn flat on the ground that always shows where the weapon is
	/// pointing, exactly how far it reaches, and what a wall is taking away from it.
	///
	/// **Why it exists.** Before this the only aim feedback was the flame cone, which appears when
	/// you fire and vanishes a fraction of a second later - so the Hunter learned their reach by
	/// spending ammo. Everything the cone draws is read straight off <see cref="HunterWeapon"/>:
	/// the angle is the damage cone's own half-angle and the length is its range, so a player who
	/// aims by the cone is aiming by the numbers the weapon actually uses. Swapping weapons
	/// reshapes it, which is the fastest way to feel what "13 m, bolt action" means next to
	/// "4.2 m, sprays".
	///
	/// **Walls cut it.** One raycast per segment against the obstacle layer, so the cone stops at
	/// cover instead of drawing through it. That is the ergonomic half of the feature: the Hunter
	/// can see that the corner they are standing behind is eating their shot before they take it.
	/// It also matches what the weapon does - hitscan damage already respects line of sight (oil
	/// burning still does not; see KNOWN-ISSUES).
	///
	/// **Drawn, not lit.** This is a mesh with an additive material, not a `Light2D`. A real light
	/// would fight the arena's lamp pools, cast into rooms it has no business in, and cost a light
	/// pass per frame; the cone only ever has to say "here is your reach", which is a shape.
	///
	/// Cost is <see cref="Segments"/> `Physics2D.Raycast` calls and one mesh rebuild per frame, for
	/// one Hunter. The vertex, colour and UV arrays are allocated once and rewritten in place.
	/// </summary>
	public class HunterVisionCone : MonoBehaviour
	{
		[Header("Shape")]
		[Tooltip("Rays across the cone. Each one is a wall test, so this is both the silhouette's resolution and the per-frame cost.")]
		[Range(8, 128)] public int Segments = 48;

		[Tooltip("Floor on the drawn half-angle, in degrees. The Harpoon's cone is a mathematical line (half-angle 0) and would draw nothing; this gives it a thin visible beam without pretending it hits wider than it does.")]
		[Range(0.5f, 15f)] public float MinimumHalfAngle = 2.5f;

		[Tooltip("Height above the floor, along the arena's -Z 'up'. Just enough to clear the oil layer without floating off the ground.")]
		public float GroundOffset = 0.04f;

		[Tooltip("Draw order. Above the floor and the oil, below the wall faces at 2 - a torch beam on the ground should disappear behind a crate, not climb it.")]
		public int SortingOrder = 1;

		[Header("Brightness")]
		[Tooltip("Alpha at the Hunter's feet. The cone is additive, so this reads as brightness rather than opacity.")]
		[Range(0f, 1f)] public float ApexAlpha = 0.30f;

		[Tooltip("Alpha at the far edge. Deliberately not zero: the end of the cone is the whole answer to 'how far do I reach', and a beam that fades to nothing has no end.")]
		[Range(0f, 1f)] public float EdgeAlpha = 0.14f;

		[Tooltip("Brightness multiplier when the weapon is out of ammo. A dim cone is the cheapest possible 'you are pulling an empty trigger'.")]
		[Range(0f, 1f)] public float EmptyBrightness = 0.35f;

		[Header("Contact")]
		[Tooltip("Brightness multiplier while the Slick is inside the cone and in the open. The Hunter is looking at the arena, not at the HUD, so the confirmation belongs on the ground.")]
		public float ContactBrightness = 2.1f;

		[Tooltip("Seconds the contact flare takes to rise and fall. Fast enough to track a moving target, slow enough not to strobe at a cone edge.")]
		public float ContactSmoothTime = 0.08f;

		private HunterWeapon _weapon;
		private SlicklinePlayer _owner;
		private SlicklinePlayer _slick;
		private SlickConcealment _slickConcealment;
		private MeshRenderer _renderer;
		private Mesh _mesh;
		private Material _material;
		private LayerMask _blockingMask;

		private Vector3[] _vertices;
		private Color[] _colors;
		private Vector2[] _uv;
		private int[] _triangles;
		private int _builtSegments = -1;

		private float _contact;
		private float _contactVelocity;

		/// <summary>
		/// Longest distance the cone actually reached on the last rebuild. Equal to the weapon's
		/// range in the open and shorter wherever a wall cut it. Exists for the scripted capture,
		/// which is the only way this feature gets machine-checked - nothing else in the build can
		/// look at a mesh and say whether it stopped at the right place.
		/// </summary>
		public float DrawnReach { get; private set; }

		/// <summary>Half-angle the cone was last drawn at, in degrees.</summary>
		public float DrawnHalfAngle { get; private set; }

		/// <summary>Whether the cone is on screen at all - false once its owner is eliminated.</summary>
		public bool IsDrawing => _renderer != null && _renderer.enabled;

		private void Awake()
		{
			_weapon = GetComponent<HunterWeapon>();
			_owner = GetComponent<SlicklinePlayer>();

			if (_weapon == null)
			{
				// Nothing to read a range or an aim off. Switching off is the right failure: the cone
				// is feedback, and feedback that guesses is worse than none.
				enabled = false;
				return;
			}

			BuildRenderer();
			Rebuild(Segments);
		}

		private void OnDestroy()
		{
			if (_mesh != null)
			{
				Destroy(_mesh);
			}
			if (_material != null)
			{
				Destroy(_material);
			}
		}

		private void BuildRenderer()
		{
			GameObject cone = new GameObject("VisionCone");
			cone.transform.SetParent(transform, false);
			// -Z is up out of the ground in this project; see ArenaTilt.
			cone.transform.localPosition = new Vector3(0f, 0f, -GroundOffset);

			_mesh = new Mesh { name = "VisionCone" };
			_mesh.MarkDynamic();
			cone.AddComponent<MeshFilter>().sharedMesh = _mesh;

			_renderer = cone.AddComponent<MeshRenderer>();
			_renderer.sharedMaterial = ConeMaterial();
			_renderer.sortingOrder = SortingOrder;
			_renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			_renderer.receiveShadows = false;
			// The mesh is rebuilt in local space around the Hunter every frame, so Unity's own
			// static bounds would be wrong the moment the character moves.
			_renderer.allowOcclusionWhenDynamic = false;
		}

		/// <summary>
		/// The project's additive particle shader over a flat white texture: the cone is light, so
		/// it should sum with the floor rather than paint over it. Falls back to the sprite shader,
		/// which is alpha-blended and slightly flatter but always present in a build.
		/// </summary>
		private Material ConeMaterial()
		{
			Shader shader = Resources.Load<Shader>("Slickline_ParticleAdditive");
			if (shader == null)
			{
				shader = Shader.Find("Sprites/Default");
			}

			_material = new Material(shader) { hideFlags = HideFlags.DontSave };
			_material.mainTexture = SlicklineShapes.Square().texture;
			return _material;
		}

		/// <summary>
		/// Allocates the mesh arrays for a segment count and writes the triangle list, which never
		/// changes afterwards. Only the positions and colours move per frame.
		/// </summary>
		private void Rebuild(int segments)
		{
			segments = Mathf.Clamp(segments, 8, 128);
			_builtSegments = segments;

			int vertexCount = segments + 2;   // apex + one rim vertex per segment boundary
			_vertices = new Vector3[vertexCount];
			_colors = new Color[vertexCount];
			_uv = new Vector2[vertexCount];
			_triangles = new int[segments * 3];

			_uv[0] = new Vector2(0f, 0.5f);
			for (int i = 0; i < segments; i++)
			{
				_triangles[i * 3] = 0;
				_triangles[i * 3 + 1] = i + 1;
				_triangles[i * 3 + 2] = i + 2;
			}
			for (int i = 0; i <= segments; i++)
			{
				_uv[i + 1] = new Vector2(1f, segments == 0 ? 0.5f : (float)i / segments);
			}

			_mesh.Clear();
			_mesh.vertices = _vertices;
			_mesh.uv = _uv;
			_mesh.colors = _colors;
			_mesh.triangles = _triangles;
		}

		/// <summary>
		/// LateUpdate, not Update: <see cref="HunterWeapon"/> resolves the aim inside the engine's
		/// ability pass during Update, and a cone built before it lags the cursor by a frame.
		/// </summary>
		private void LateUpdate()
		{
			if (_weapon == null)
			{
				return;
			}

			bool visible = _weapon.isActiveAndEnabled && (_owner == null || _owner.IsAlive);
			if (_renderer.enabled != visible)
			{
				_renderer.enabled = visible;
			}
			if (!visible)
			{
				return;
			}

			if (_builtSegments != Mathf.Clamp(Segments, 8, 128))
			{
				Rebuild(Segments);
			}

			if (_blockingMask == 0)
			{
				_blockingMask = _weapon.BlockingLayers;
			}

			UpdateMesh();
		}

		private void UpdateMesh()
		{
			Vector2 origin = transform.position;
			Vector2 aim = _weapon.AimDirection;
			float range = Mathf.Max(0.5f, _weapon.CurrentRange);
			float halfAngle = Mathf.Max(MinimumHalfAngle, _weapon.CurrentHalfAngle);
			float baseAngle = Mathf.Atan2(aim.y, aim.x);

			Color tint = _weapon.CurrentMode.Color;
			float brightness = _weapon.State == HunterWeapon.WeaponState.Empty ? EmptyBrightness : 1f;

			// The contact flare is damped rather than switched, so a Slick crossing the cone edge
			// pulses instead of strobing on and off with its own footsteps.
			float contactTarget = HasContact(origin, aim, range, halfAngle) ? 1f : 0f;
			_contact = Mathf.SmoothDamp(_contact, contactTarget, ref _contactVelocity, ContactSmoothTime);
			brightness *= Mathf.Lerp(1f, ContactBrightness, _contact);
			// Contact also washes the cone toward white, because brightness alone is hard to judge
			// against a floor whose own brightness varies lamp to lamp.
			tint = Color.Lerp(tint, Color.white, _contact * 0.45f);

			_vertices[0] = Vector3.zero;
			_colors[0] = new Color(tint.r, tint.g, tint.b, ApexAlpha * brightness);

			DrawnHalfAngle = halfAngle;
			float longest = 0f;

			for (int i = 0; i <= _builtSegments; i++)
			{
				float t = (float)i / _builtSegments;
				float angle = baseAngle + Mathf.Lerp(-halfAngle, halfAngle, t) * Mathf.Deg2Rad;
				Vector2 direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));

				float reach = range;
				RaycastHit2D hit = Physics2D.Raycast(origin, direction, range, _blockingMask);
				if (hit.collider != null)
				{
					reach = hit.distance;
				}

				_vertices[i + 1] = new Vector3(direction.x * reach, direction.y * reach, 0f);
				longest = Mathf.Max(longest, reach);

				// Soften the two angular edges so the cone reads as a beam rather than a cut-out
				// triangle. The far edge keeps most of its alpha - that edge is the reach answer.
				float edge = Mathf.Abs(t * 2f - 1f);
				float sideFade = 1f - edge * edge * 0.75f;
				_colors[i + 1] = new Color(tint.r, tint.g, tint.b, EdgeAlpha * brightness * sideFade);
			}

			DrawnReach = longest;

			_mesh.vertices = _vertices;
			_mesh.colors = _colors;
			_mesh.RecalculateBounds();
		}

		/// <summary>
		/// True when a live, *visible* Slick is inside the cone and not behind cover - the same
		/// three tests the weapon makes before it deals damage, so the flare never promises a shot
		/// that would miss.
		///
		/// The visibility test is the important one. A Slick submerged in its own oil is hidden, and
		/// that is one of its two defences; a cone that lit up whenever it was swept across hidden
		/// ground would be a wall-hack with extra steps, and would quietly delete the mechanic. So
		/// the flare confirms a target the Hunter can already see - it is feedback, not detection.
		/// The Motion Sensor and the Dragline remain the ways to find a hidden Slick.
		/// </summary>
		private bool HasContact(Vector2 origin, Vector2 aim, float range, float halfAngle)
		{
			SlicklinePlayer slick = ResolveSlick();
			if (slick == null || !slick.IsAlive)
			{
				return false;
			}

			if (_slickConcealment != null
			    && _slickConcealment.Concealment01 > 0.5f
			    && !_slickConcealment.IsRevealed)
			{
				return false;
			}

			Vector2 offset = slick.Position - origin;
			float distance = offset.magnitude;
			if (distance > range || distance < 0.001f)
			{
				return false;
			}

			Vector2 direction = offset / distance;
			if (Vector2.Angle(aim, direction) > halfAngle)
			{
				return false;
			}

			return Physics2D.Raycast(origin, direction, distance, _blockingMask).collider == null;
		}

		/// <summary>
		/// The Slick and its concealment, found once. There is exactly one and it lives for the
		/// round, so re-scanning the player list every frame would buy nothing.
		/// </summary>
		private SlicklinePlayer ResolveSlick()
		{
			if (_slick != null)
			{
				return _slick;
			}

			RoundManager round = RoundManager.Instance;
			if (round == null)
			{
				return null;
			}

			for (int i = 0; i < round.PlayerCount; i++)
			{
				SlicklinePlayer player = round.GetPlayer(i);
				if (player == null || player.Role != PlayerRole.Slick)
				{
					continue;
				}

				_slick = player;
				_slickConcealment = player.GetComponent<SlickConcealment>();
				return _slick;
			}

			return null;
		}
	}
}
