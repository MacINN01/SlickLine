using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Slickline.Tests
{
	/// <summary>
	/// Rules the oil layer must keep. These exist because the oil grid is the one system every
	/// other system leans on - the Slick's speed and fuel, the Hunter's weapon, the beacons and the
	/// win condition all ask it questions - and because its behaviour is invisible in a screenshot
	/// until it is already wrong.
	///
	/// Play mode rather than edit mode: scorch expiry runs off Update and Time.time.
	/// Run headless with:
	///   Unity.exe -batchmode -projectPath . -runTests -testPlatform PlayMode -testResults results.xml
	/// </summary>
	public class OilFieldTests
	{
		private OilField _field;
		private GameObject _fieldObject;

		private const float CellSize = 0.5f;

		[SetUp]
		public void SetUp()
		{
			// Built inactive so the arena size is in place before Awake runs the grid allocation.
			_fieldObject = new GameObject("TestOilField");
			_fieldObject.SetActive(false);

			_field = _fieldObject.AddComponent<OilField>();
			_field.ArenaSize = new Vector2(20f, 20f);
			_field.CellSize = CellSize;
			_field.CreepEnabled = false;   // creep is driven explicitly per test
			_field.BakeObstacles = false;  // no colliders in these scenes unless a test adds them

			_fieldObject.SetActive(true);
		}

		[TearDown]
		public void TearDown()
		{
			if (_fieldObject != null)
			{
				Object.DestroyImmediate(_fieldObject);
			}
		}

		#region Basics

		[Test]
		public void AddOil_MarksCellsInsideTheRadiusOnly()
		{
			_field.AddOil(Vector2.zero, 2f);

			Assert.IsTrue(_field.IsOiled(Vector2.zero), "centre should be oiled");
			Assert.IsTrue(_field.IsOiled(new Vector2(1.5f, 0f)), "inside the radius should be oiled");
			Assert.IsFalse(_field.IsOiled(new Vector2(4f, 0f)), "outside the radius should stay dry");
		}

		[Test]
		public void OilCellCount_TracksAddsAndRemovesExactly()
		{
			int added = _field.AddOil(Vector2.zero, 3f);
			Assert.AreEqual(added, _field.OilCellCount, "count should match the cells reported added");

			int removed = _field.RemoveOil(Vector2.zero, 3f);
			Assert.AreEqual(added, removed, "removing the same disc should take back the same cells");
			Assert.AreEqual(0, _field.OilCellCount, "count should return to zero");
		}

		[Test]
		public void AddOil_DoesNotDoubleCountCellsAlreadyOiled()
		{
			int first = _field.AddOil(Vector2.zero, 2f);
			int second = _field.AddOil(Vector2.zero, 2f);

			Assert.Greater(first, 0);
			Assert.AreEqual(0, second, "re-oiling the same ground must cost nothing - the Slick's fuel depends on it");
		}

		#endregion

		#region Beacons

		[Test]
		public void SealArea_ClearsOilAndRefusesItPermanently()
		{
			_field.AddOil(Vector2.zero, 3f);
			_field.SealArea(Vector2.zero, 2f);

			Assert.IsFalse(_field.IsOiled(Vector2.zero), "sealing should clear the oil");

			_field.AddOil(Vector2.zero, 1f);
			Assert.IsFalse(_field.IsOiled(Vector2.zero), "sealed ground must never accept oil again");
		}

		#endregion

		#region Flamethrower and scorching

		[Test]
		public void RemoveOilInCone_BurnsForwardAndLeavesTheGroundBehindAlone()
		{
			_field.AddOil(Vector2.zero, 6f);

			_field.RemoveOilInCone(new Vector2(-4f, 0f), Vector2.right, 5f, 20f);

			Assert.IsFalse(_field.IsOiled(new Vector2(-1f, 0f)), "oil in front of the nozzle should burn");
			Assert.IsTrue(_field.IsOiled(new Vector2(-4f, 4f)), "oil off to the side should survive");
		}

		[Test]
		public void BurntGroundIsScorchedAndRefusesOilWhileItLasts()
		{
			_field.AddOil(Vector2.zero, 5f);
			_field.RemoveOilInCone(new Vector2(-3f, 0f), Vector2.right, 4f, 25f);

			Assert.IsTrue(_field.IsScorched(Vector2.zero), "burnt ground should be scorched, not merely dry");

			_field.AddOil(Vector2.zero, 0.5f);
			Assert.IsFalse(_field.IsOiled(Vector2.zero),
				"scorched ground must refuse fresh oil - this is what keeps a burned lane open");
		}

		[UnityTest]
		public IEnumerator ScorchedGroundRecoversAfterItsDuration()
		{
			_field.ScorchDuration = 0.4f;

			_field.AddOil(Vector2.zero, 3f);
			_field.RemoveOilInCone(new Vector2(-2f, 0f), Vector2.right, 3f, 30f);
			Assert.IsTrue(_field.IsScorched(Vector2.zero));

			yield return new WaitForSeconds(_field.ScorchDuration + 0.4f);

			Assert.IsFalse(_field.IsScorched(Vector2.zero), "scorch should expire, or the arena fills with dead ground");

			_field.AddOil(Vector2.zero, 0.5f);
			Assert.IsTrue(_field.IsOiled(Vector2.zero), "recovered ground should accept oil again");
		}

		[UnityTest]
		public IEnumerator ScorchedLaneSurvivesCreep()
		{
			// The regression this whole feature exists to prevent: a burned lane closing up again
			// on the next creep pass.
			_field.ScorchDuration = 5f;
			_field.CreepChance = 1f; // creep as hard as it possibly can
			_field.CreepNeighboursRequired = 3;

			_field.AddOil(Vector2.zero, 5f);
			_field.RemoveOilInCone(new Vector2(-4f, 0f), Vector2.right, 5f, 25f);
			Assert.IsFalse(_field.IsOiled(Vector2.zero), "lane should start clear");

			for (int i = 0; i < 5; i++)
			{
				_field.Creep();
				yield return null;
			}

			Assert.IsFalse(_field.IsOiled(Vector2.zero),
				"creep must not reclaim a scorched lane while the scorch is still live");
		}

		#endregion

		#region Creep

		[Test]
		public void Creep_LeavesAnIsolatedCellAlone()
		{
			_field.CreepChance = 1f;
			_field.CreepNeighboursRequired = 3;

			// A single cell: every neighbour sees exactly one oiled cell, which is below threshold.
			// The point has to sit exactly on a cell centre, or a radius this small catches nothing:
			// with a 20x20 arena the grid origin is (-10,-10), so centres land on odd multiples of
			// half a cell.
			Vector2 cellCentre = new Vector2(CellSize * 0.5f, CellSize * 0.5f);
			_field.AddOil(cellCentre, CellSize * 0.4f);
			int before = _field.OilCellCount;
			Assert.AreEqual(1, before, "test needs exactly one oiled cell to be meaningful");

			for (int i = 0; i < 10; i++)
			{
				_field.Creep();
			}

			Assert.AreEqual(before, _field.OilCellCount,
				"a lone droplet must never grow, or every stray cell becomes a slick");
		}

		[Test]
		public void Creep_GrowsABlobButOnlyGradually()
		{
			_field.CreepChance = 1f; // removes the randomness; the threshold is what's under test
			_field.CreepNeighboursRequired = 3;

			_field.AddOil(Vector2.zero, 2f);
			int before = _field.OilCellCount;

			_field.Creep();
			int afterOnePass = _field.OilCellCount;

			Assert.Greater(afterOnePass, before, "a real blob should still be able to grow");
			Assert.Less(afterOnePass, before * 2,
				"one pass must not double the slick - creep is meant to crawl, not explode");
		}

		[Test]
		public void Creep_RespectsTheCellCap()
		{
			_field.CreepChance = 1f;
			_field.CreepNeighboursRequired = 1; // let everything qualify
			_field.CreepMaxCellsPerPass = 5;

			_field.AddOil(Vector2.zero, 4f);
			int before = _field.OilCellCount;

			_field.Creep();

			Assert.LessOrEqual(_field.OilCellCount - before, 5,
				"the per-pass cap is what keeps creep's cost flat on a big slick");
		}

		#endregion

		#region Creep reach

		[Test]
		public void Creep_StopsPastItsMaximumDistance()
		{
			// The point of the whole feature: a puddle nobody touches settles into a bounded halo
			// instead of eventually owning the arena.
			_field.CreepChance = 1f;
			_field.CreepNeighboursRequired = 1; // creep as aggressively as the rules allow
			_field.CreepMaxCellsPerPass = 100000;
			_field.CreepDistanceDecay = true;
			_field.CreepMaxDistance = 2;
			_field.ThicknessEnabled = false; // thickness is not what's under test here

			_field.AddOil(Vector2.zero, 2f);

			for (int i = 0; i < 40; i++)
			{
				_field.Creep();
			}

			// The spill reaches 2 units; 2 more cells of creep is 1 more unit. Anything past that
			// and the halo is unbounded.
			float reach = 2f + _field.CreepMaxDistance * CellSize;
			Assert.IsTrue(_field.IsOiled(new Vector2(reach - CellSize, 0f)),
				"creep should still fill the halo out to its limit");
			Assert.IsFalse(_field.IsOiled(new Vector2(reach + CellSize * 2f, 0f)),
				"creep must never reach past CreepMaxDistance, however long it is left alone");
		}

		[Test]
		public void Creep_DistanceIsMeasuredFromOilTheSlickLaid()
		{
			_field.CreepChance = 1f;
			_field.CreepNeighboursRequired = 1;
			_field.CreepMaxDistance = 6;
			_field.ThicknessEnabled = false;

			_field.AddOil(Vector2.zero, 2f);
			Assert.AreEqual(0, _field.SpreadDistanceAt(Vector2.zero),
				"oil the Slick laid is the source everything else measures from");

			_field.Creep();

			// The first ring of crept cells sits one step out, whatever else happens later.
			Vector2 justOutside = new Vector2(2f + CellSize * 0.5f, 0f);
			Assert.AreEqual(1, _field.SpreadDistanceAt(justOutside),
				"a cell taken straight off the spill should be one step from source");
		}

		[Test]
		public void Creep_DrivingBackOverStaleOilRenewsItsReach()
		{
			// Territory is won by covering ground, not by parking: re-oiling a cell resets it to a
			// source, which lets the halo push out from there.
			_field.CreepChance = 1f;
			_field.CreepNeighboursRequired = 1;
			_field.CreepMaxCellsPerPass = 100000;
			_field.CreepMaxDistance = 2;
			_field.ThicknessEnabled = false;

			_field.AddOil(Vector2.zero, 2f);
			for (int i = 0; i < 20; i++)
			{
				_field.Creep();
			}

			float stalledEdge = 2f + _field.CreepMaxDistance * CellSize;
			Vector2 beyond = new Vector2(stalledEdge + CellSize * 2f, 0f);
			Assert.IsFalse(_field.IsOiled(beyond), "creep should have stalled at its limit first");

			// The Slick drives out to the stalled edge and lays fresh oil there.
			_field.AddOil(new Vector2(stalledEdge - CellSize, 0f), 1f);
			for (int i = 0; i < 20; i++)
			{
				_field.Creep();
			}

			Assert.IsTrue(_field.IsOiled(beyond),
				"oil laid at the frontier should re-anchor it, letting creep push further out");
		}

		#endregion

		#region Oil thickness

		[Test]
		public void OilSettlesIntoThickOilAfterEnoughUndisturbedPasses()
		{
			_field.ThicknessEnabled = true;
			_field.ThickPromotionPasses = 3;
			_field.CreepChance = 0f; // isolate ageing from spreading

			_field.AddOil(Vector2.zero, 2f);
			Assert.IsFalse(_field.IsThickOil(Vector2.zero), "fresh oil should start thin");

			for (int i = 0; i <= _field.ThickPromotionPasses; i++)
			{
				_field.Creep();
			}

			Assert.IsTrue(_field.IsThickOil(Vector2.zero),
				"oil left alone long enough should settle into thick oil");
			Assert.IsTrue(_field.IsOiled(Vector2.zero),
				"thick oil must still count as oil - the Slick's speed and the HUD depend on it");
		}

		[Test]
		public void ThickOilTakesTwoBurnsToClear()
		{
			// The reason thickness exists: a settled slick costs the Hunter more flame than a fresh
			// one, so hitting a spread early is worth something.
			_field.ThicknessEnabled = true;
			_field.ThickPromotionPasses = 2;
			_field.CreepChance = 0f;
			// Deliberately left at its default spread. The scorch ring reaches cells the cone's own
			// row-order walk has not visited yet, so with a naive implementation a thick cell gets
			// peeled by its neighbour and then burned outright later in the same sweep - costing one
			// pass instead of two. Setting this to 0 would hide exactly the bug worth catching.
			Assert.Greater(_field.ScorchSpreadCells, 0, "this test is only meaningful with a scorch ring");

			_field.AddOil(Vector2.zero, 3f);
			for (int i = 0; i <= _field.ThickPromotionPasses; i++)
			{
				_field.Creep();
			}
			Assert.IsTrue(_field.IsThickOil(Vector2.zero), "test needs settled oil to be meaningful");

			_field.RemoveOilInCone(new Vector2(-2f, 0f), Vector2.right, 3f, 30f);
			Assert.IsTrue(_field.IsOiled(Vector2.zero),
				"one pass of flame should not clear thick oil outright");
			Assert.IsFalse(_field.IsThickOil(Vector2.zero),
				"the first burn should peel thick oil back to thin");

			_field.RemoveOilInCone(new Vector2(-2f, 0f), Vector2.right, 3f, 30f);
			Assert.IsFalse(_field.IsOiled(Vector2.zero), "the second burn should finish the job");
			Assert.IsTrue(_field.IsScorched(Vector2.zero),
				"and leave scorched ground behind, same as burning thin oil");
		}

		#endregion
	}
}
