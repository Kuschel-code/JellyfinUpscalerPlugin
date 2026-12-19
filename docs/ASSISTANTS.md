# GitHub Free and project assistants

The [Actions tab](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/actions) contains the automated checks. They use standard hosted runners for this public repository. No paid AI service, private runner or Copilot subscription is required for these checks.

## Run a report

Open [Project assistants](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/actions/workflows/project-assistants.yml), select **Run workflow**, leave the branch on **main**, choose a role and open the completed run summary. Use the website if your mobile app does not show the run button. Running a workflow requires repository write access. Results on this repository are public. Use only a public issue number in the optional field.

| Role | Free report or automated check |
| --- | --- |
| Model Scout | Recent model checks and a link to [Model agent](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/actions/workflows/model-agent.yml). Select **scan** there for a fresh read-only comparison. |
| Bug Hunter | Categorizes a public issue and suggests reproduction steps. Review the failing test or reproduce on a test server before changing code. |
| Compatibility Agent | Shows the latest [platform checks](https://github.com/Kuschel-code/JellyfinUpscalerPlugin/actions/workflows/compatibility.yml), including Windows, macOS, Linux and the separate ROCm image build. |
| Release Manager | Downloads the latest alpha, validates the runtime files, SHA-256, metadata and release notes, and compares all three live stable feeds. |
| Support Agent | Produces a draft troubleshooting reply using rules. Review it before sharing. The workflow never posts comments. |

Only the separate weekly [Model agent](../.github/model-agent/README.md) can publish a qualifying new model as an alpha. It runs on Monday at 06:37 UTC. Platform checks run on Tuesday at 05:12 UTC against the most recent published alpha, on pushes to alpha branches and on demand. A hosted build cannot establish real GPU throughput.

## Optional Copilot sessions

The [five profiles](../.github/agents) provide instructions for compatible Copilot clients. A profile alone does not start a session. Availability depends on your client, account access and applicable limits. The profiles are optional and no workflow invokes Copilot.

In GitHub Mobile, open Copilot and choose **New Session**. Select the repository, choose the correct base branch and look for the profile in the agent picker. Use **main** for the public site and the latest **alpha/** branch for the preview plugin. For example, ask Compatibility Agent to compare the latest Windows runner results with the DirectML instructions. The Agents list shows sessions. Actions runs appear separately.

[Mobile sessions](https://docs.github.com/en/copilot/how-tos/use-copilot-agents/cloud-agent/use-cloud-agent-on-mobile) · [Custom agent profiles](https://docs.github.com/en/copilot/how-tos/copilot-on-github/customize-copilot/customize-cloud-agent/create-custom-agents) · [GitHub Actions billing](https://docs.github.com/en/billing/concepts/product-billing/github-actions)
