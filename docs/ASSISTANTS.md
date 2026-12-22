# GitHub Free and project assistants

The [Actions tab](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/actions) contains the automated checks. They use standard hosted runners for this public repository. They need no paid AI service, private runner or Copilot subscription.

## Run a report

Open [Project assistants](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/actions/workflows/project-assistants.yml), select **Run workflow**, leave the branch on **main**, choose a role and open the completed run summary. Use the website if your mobile app does not show the run button. Running a workflow requires repository write access. Results on this repository are public. Use only a public issue number in the optional field.

| Role | Free report or automated check |
| --- | --- |
| Model Scout | Recent model checks and a link to [Model agent](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/actions/workflows/model-agent.yml). Select **scan** there for a fresh read-only comparison. |
| Bug Hunter | Categorizes a public issue and suggests reproduction steps. Review the failing test or reproduce on a test server before changing code. |
| Compatibility Agent | Shows the latest [platform checks](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/actions/workflows/compatibility.yml), including Windows, macOS, Linux and the separate ROCm image build. |
| Release Manager | Downloads the latest stable release and the latest alpha, validates their runtime files, checksums and metadata, and checks that all three live feeds offer the stable ZIP. |
| Support Agent | Produces a draft troubleshooting reply using rules. Review it before sharing. The workflow never posts comments. |

Only the separate weekly [Model agent](../.github/model-agent/README.md) can publish a qualifying new model as an alpha. While the stable release is newer than the newest alpha, it only scans and reports. It runs on Monday at 06:37 UTC. Platform checks run on Tuesday at 05:12 UTC against the most recent published alpha, on pushes to alpha branches and on demand. A hosted build cannot establish real GPU throughput.

## Agents tab (Copilot)

The repository's [Agents tab](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/agents) starts Copilot sessions that read the code, change it on a branch and open a pull request. GitHub includes this in every Copilot plan. Copilot Free has a small monthly allowance, and maintainers of popular open source projects may get Copilot Pro for free ([plans](https://docs.github.com/en/copilot/get-started/plans)). The repository owner has to activate Copilot and accept its terms first.

The repository is prepared for it:

- [Five profiles](../.github/agents) appear in the agent picker.
- [AGENTS.md](../AGENTS.md) holds the project rules and known traps.
- [copilot-setup-steps.yml](../.github/workflows/copilot-setup-steps.yml) installs .NET, Python and the test tools before a session on GitHub Actions starts.

Good first tasks: ask **Bug Hunter** to reproduce one open issue and add a failing test, or ask **Release Manager** to audit the latest release. Use **main** as the base, or the latest **alpha/** branch for preview features. Review every pull request before merging. Sessions never receive the signing key or the Docker Hub token, so they cannot publish a release.

Scheduled automations in the Agents tab work only in private repositories. Here the weekly workflows above do that job.

[Start a session](https://docs.github.com/en/copilot/how-tos/use-copilot-agents/cloud-agent/use-cloud-agent-on-github) · [Custom agent profiles](https://docs.github.com/en/copilot/how-tos/copilot-on-github/customize-copilot/customize-cloud-agent/create-custom-agents) · [GitHub Actions billing](https://docs.github.com/en/billing/concepts/product-billing/github-actions)
