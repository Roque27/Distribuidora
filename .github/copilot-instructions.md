# GitHub Copilot workspace instructions

## Project overview

This workspace contains the `Distribuidora` system for distributing consumer products. At present, the repository has a single `README.md` file and no other visible source or build files.

## What Copilot should do

- Help the user based on available workspace files.
- Prefer asking clarifying questions when essential files or configuration are missing.
- Avoid inventing project structure, build systems, or technologies not present in the workspace.

## How to work in this workspace

- Use `README.md` as the only documented source of project context.
- If the user asks for implementation, first confirm whether additional source files or the full repository root are available.
- Do not assume language, framework, or tooling unless the user provides evidence.

## When asking for more information

If the user requests code changes or debugging and the workspace lacks source files, ask:

- "Can you provide the project source files or the root folder containing the implementation?"
- "Do you have a specific language, framework, or build configuration for this repository?"

## Notes

- This workspace currently does not expose any build, test, or configuration files.
- Treat the repository as incomplete until more files are provided.
