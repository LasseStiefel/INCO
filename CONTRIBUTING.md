# Contributing to SimBridge

Contributions are welcome. If you improve the app, please consider sharing the change with this project so others can benefit. The GPLv3 license does not require you to submit changes upstream.

Propose source changes in the [SimBridge repository](https://github.com/LasseStiefel/SimBridge). For a bug in an installer or published build, include its release tag so maintainers can match the report to the right source.

## Before you start

- Check existing issues and pull requests before starting substantial work. Open an issue to discuss a large change or a new connector.
- Read the [development guide](docs/DEVELOPMENT.md) for setup, architecture, and checks. For a new node, also read the [component standard](docs/COMPONENT_STANDARD.md).
- Do not commit credentials, `.env`, workflow files containing secrets, private data, or generated workspace files. Review your diff before submitting it.

## Submit a change

1. Make a focused change and explain the behavior it adds or fixes.
2. Update relevant documentation when setup, behavior, settings, or data formats change.
3. Run the relevant checks from the development guide and state which passed. Mention any checks you could not run, including external integrations.
4. Open a pull request with a short summary, reproduction or usage steps, and screenshots for visible UI changes.

By submitting a contribution, you confirm that you have the right to submit it and agree to license it under the repository's [GNU GPL version 3](LICENSE). Keep third-party code and assets out of your contribution unless their licenses permit redistribution under this project license; include required notices and identify their origin in the pull request.

Maintainers review contributions for fit, quality, and licensing. A pull request may need revision before it can be merged.
