# Contributing to BIM Engineering Suite

Thank you for your interest in contributing!

## Guidelines

1. **Fork & Branch**: Create a feature branch from `main` (e.g., `feat/revit-handrail-option` or `fix/pcf-flange-angle`).
2. **Keep binaries out of Git**: Never commit Autodesk DLLs (`RevitAPI.dll`, `Interop.RobotOM.dll`, etc.), compiled `.dll`/`.exe` files, or `.rvt`/`.dwg` project files.
3. **Shared rules go in `common/`**: If a geometry or engineering rule applies to both Revit and Advance Steel, implement it in `common/` so both plugins stay consistent.
4. **Pull Requests**: Describe what changed, which Autodesk software version was tested, and include reproduction steps if fixing a bug.

## License

By contributing, you agree that your contributions will be licensed under the MIT License.
