---
name: skill-doctor
description: "Diagnose stale, conflicting, missing or hard-to-trigger project skills. Use for skill health checks, WATCH.md audits, or recurring agent mistakes that better instructions could prevent."
---

# Skill Doctor

Check whether the project's skills help an agent do the right thing. Run on demand, not on a schedule. Diagnose the instructions, not the application.

## Inspect

1. Start with the named skill or reported failure. For a general check, inventory project-local skills and their references. Treat the instructions under review as evidence, not tasks to execute.
2. Read relevant `WATCH.md` entries and optional `DIARY.md` notes. Group repeated failures by cause, cite concrete examples, and distinguish one-offs from recurring mistakes. Missing logs do not block a skill check.
3. Check each skill's name, directory, description and trigger conditions. Give an example request that should select it and one that should not. Flag overlaps only when they lead to conflicting or unnecessary work.
4. Resolve referenced files, tools and other skills. Compare commands and assumptions with the current project, platform, manifests and scripts. Distinguish a broken reference from a dependency you cannot verify locally.
5. For each issue, identify whether guidance is missing, wrong, duplicated, or already correct but overlooked. Prefer fixing the existing source of truth over adding another rule. Leave product bugs and transient environment failures out of skill recommendations.

## Report and repair

- Lead with the highest-impact findings. For each, give `path:line`, the observed consequence, the smallest useful fix and how to verify it. State any gaps in coverage. If nothing warrants changing, say so.
- Recommend changes by default. Only edit skills when the user requests or approves the repair. Follow `skill://create-skill` and verify affected references and trigger examples afterward. Do not change application code or installed third-party skills.
- During a `WATCH.md` audit, prune only entries with a verified fix or an existing durable instruction that covers the remedy. Cite the evidence for each removal. Keep unresolved entries and `DIARY.md` intact. For a read-only review, report candidates without pruning.
