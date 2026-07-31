# Working on Slickline

Several Claude sessions work this repo at once, out of git worktrees under
`.claude/worktrees/`. They share **one git repository** and **one Unity editor**, and they cannot
see each other. Almost every incident here has come from forgetting that.

## The Unity editor is shared

One editor runs, on the main checkout `C:\Users\dddse\Slickline`, bridge on port 6400. It serves
one command at a time, and a domain reload kills whatever is in flight.

A `PreToolUse` hook in `~/.claude/settings.json` leases the editor to one session at a time. If a
Unity MCP call is denied with "driven by another Claude session", **do not retry in a loop** — do
work that doesn't need the editor, or tell the user it's busy. The lease frees itself after 120 s
if the holder dies.

While you hold the lease:

- Read the `editor_state` resource and check `data.advice.ready_for_tools` before sending commands.
  A busy editor accepts the call and never answers it.
- `refresh_unity` with `mode: if_dirty, scope: scripts`. Never `mode: force` / `scope: all` — on
  2026-07-31 that landed on top of a 239-file merge, stacked 48 consecutive timeouts and took the
  bridge down.
- After a merge or a big import, let the editor settle before touching it at all.
- Expect an assembly reload to kill in-flight commands. That is normal; reissue, don't escalate.

Compile errors show up in `Logs/Editor.log` (`grep "error CS"`) even when the bridge is unreachable.
So does anything logged at startup or in play mode.

## The live branch is `upgrade/unity-6`

`main` is the stale 2022.3 built-in-pipeline demo. Worktrees are frequently cut from `main` or from
a stale point on the unity-6 line — check before writing a line of code:

```bash
git rev-list --count HEAD..upgrade/unity-6
```

Non-zero, and `git rev-list --count upgrade/unity-6..HEAD` is 0? `git merge --ff-only upgrade/unity-6`
is free. Skipping this check has cost two full re-ports.

## Before you touch the main checkout

It regularly carries another session's uncommitted work. `git status` there first. Copying worktree
files over it destroys that work — if the paths overlap, say so and skip the sync rather than
clobbering.

## The arena scene is generated

`Assets/Slickline/Scenes/Arena.unity` is built by `SlicklineSceneBuilder` and committed. Two agents
regenerating it produce a conflict across tens of thousands of lines. Resolve by keeping one side's
rebuild wholesale and re-applying your component to it against the new fileIDs — never hand-merge
the hunks. Check that the objects your change depends on still sit where you expected.

Changing a script's default field value does nothing to the shipped scene: the value is serialized
in the scene asset and needs a rebuild, or a runtime self-heal.
