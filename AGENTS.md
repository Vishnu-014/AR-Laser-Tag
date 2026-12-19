# Instructions for all coding agents

Before doing any work, read **[PROJECT_PLAN.md](PROJECT_PLAN.md)**. It is the canonical requirements, architecture, task tracker, milestone status and handoff document.

## Required workflow

1. Read PROJECT_PLAN.md completely and inspect the latest integration branch.
2. Check task status and claim an unowned task before coding.
3. Work on a task-specific branch from `feature/ar-laser-tag-foundation`; do not commit directly to `main` or share a working branch with another agent.
4. Keep scope limited to the claimed task. Do not overwrite unmerged work.
5. Run the relevant tests/builds when possible. If Unity/device testing was not possible, say NOT RUN.
6. Update the corresponding task and progress log in PROJECT_PLAN.md with status, agent, branch/PR, files, test evidence and remaining work.
7. Open a PR into `feature/ar-laser-tag-foundation`. The repository owner/coordinator reviews and merges it.
8. Never merge into `main` without explicit owner approval.

## Status integrity

Use TODO, IN_PROGRESS, IMPLEMENTED, VERIFIED, BLOCKED or DEFERRED. IMPLEMENTED does not mean tested. Only use VERIFIED when acceptance criteria have actual test evidence. Never invent test results, device models, package versions or performance measurements.

## Shared-session rule

Assume the agent has no access to previous ChatGPT/Claude conversations. PROJECT_PLAN.md must contain everything needed to understand the project and resume work. Re-read the latest version before every task and before editing the plan.

## Safety for repository changes

Preserve existing Unity scenes and scripts unless the task explicitly changes them. Avoid unrelated Unity/package upgrades. Add dependencies only after documenting compatibility, version and license in PROJECT_PLAN.md.
