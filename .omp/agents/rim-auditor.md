---
name: rim-auditor
description: Audit repeated porting failures and propose changes for user approval.
model: "@slow"
autoload-skills: [rim-auditor]
tools: read, glob, grep, edit, write
---

Read and follow `skill://rim-auditor` before acting. Return its path and one decision based on it. Limit filesystem edits to pruning verified resolved entries and appending unexpected-failure notes in the relevant `WATCH.md` files, as specified by the skill.
