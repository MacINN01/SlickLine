# Advanced AI

Source: <https://topdown-engine-docs.moremountains.com/advanced-ai.html> — paraphrased.

## Model

`AIBrain` holds states. A **state** = one or more `AIAction`s (what it does) + one or more
`AITransition`s (when to leave). A transition holds `AIDecision`s, evaluated every frame, and names
the destination state for true and/or false.

Setup: build the Character with its abilities → add `AIBrain` → add the `AIAction` and `AIDecision`
components → in the brain, create states, assign actions, add transitions with decisions and target
states. Bind the brain to `Character.CharacterBrain`. Nest actions and decisions on child objects to
keep the inspector readable.

## AIAction classes

`AIActionAimObject`, `AIActionAimWeaponAtMovement`, `AIActionAimWeaponAtTarget2D`,
`AIActionChangeWeapon`, `AIActionCrouchStart` / `Stop`, `AIActionDash`, `AIActionDoNothing`,
`AIActionMMFeedbacks`, `AIActionFaceTowardsTarget2D`, `AIActionMoveAwayFromTarget2D` / `3D`,
`AIActionMovePatrol2D` / `3D`, `AIActionInvertPatrolDirection`, `AIActionMoveRandomly2D` / `3D`,
`AIActionMoveRandomlyGrid`, `AIActionMoveTowardsTarget2D` / `3D`, `AIActionPathfinderToPatrol3D`,
`AIActionPathfinderToTarget3D`, `AIActionReload`, `AIActionResetTarget`,
`AIActionRotateConeOfVision2D`, `AIActionRotateTowardsTarget2D` / `3D`, `AIActionRunStart` / `Stop`,
`AIActionSelfDestruct`, `AIActionSetLastKnownPositionAsTarget`, `AIActionSetPlayerAsTarget`,
`AIActionShoot2D` / `3D`, `AIActionSwapBrain` (boss phases), `AIActionUnityEvents`.

## AIDecision classes

`AIDecisionDetectTargetConeOfVision2D` / `3D`, `AIDecisionDetectTargetLine2D` / `3D`,
`AIDecisionConditionState`, `AIDecisionTargetRadius2D` / `3D`, `AIDecisionPathToTargetExists`,
`AIDecisionDistanceToTarget`, `AIDecisionGrounded`, `AIDecisionHealth`, `AIDecisionHit`,
`AIDecisionLineOfSightToTarget2D` / `3D`, `AIDecisionMMPathEndReached`, `AIDecisionNextFrame`,
`AIDecisionRandom`, `AIDecisionReloadNeeded`, `AIDecisionTargetFacingAI2D`,
`AIDecisionTargetIsAlive`, `AIDecisionTargetIsNull`, `AIDecisionTimeInState`,
`AIDecisionTimeSinceStart`.

## Custom

- Action: override `Initialization()`, `PerformAction()`, `OnEnterState()`. `PerformAction` runs
  every frame the state is active.
- Decision: evaluate and return a bool, called per frame by its transition.

## Slickline note

No AI in this project — both characters are human-controlled. The `AIBrain` stack is the obvious
route if a bot opponent is ever needed; `AIDecisionDistanceToTarget` plus a custom decision reading
`OilField.IsOiled` would express "chase only while the Slick is off oil".
