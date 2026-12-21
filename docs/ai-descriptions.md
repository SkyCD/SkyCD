# AI-generated media descriptions

Install [AI Media Descriptions](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Ai) from the SkyCD Marketplace. It generates and saves media descriptions through a
configured AI service. Install the [ACP AI Provider](https://github.com/SkyCD/SkyCD.Plugin.Ai.Description)
to use an Agent Client Protocol agent, or the
[OpenAI-compatible provider](https://github.com/SkyCD/SkyCD.Plugin.Ai.Provider) to use a direct endpoint.

Configure and save the agent or endpoint in Options. In **AI Media Descriptions**, select the service,
set the output language and instructions, and choose which kinds of cached context it may receive.
The selector shows each service’s Location, where it processes the prompts and attachments you send. Choose **No service selected**
to disable generation.

Use **Generate** from the entry's Properties dialog or use **Fill Missing Data** to complete missing metadata. Both actions use the standard metadata workflow. Generation uses the permitted cached context,
and metadata-only generation requires explicit opt-in. When an import supplies an original file,
the plugin can read up to 4 MiB of UTF-8 text or supported image and audio data. The provider receives
only the submitted bytes or text. The catalog saves the result only while its source snapshot still matches.
Stored descriptions remain readable after a provider is removed, and **Clear** removes only the AI text.

Translation and AI Content Filtering use the same configured services and have their own service
selectors and instructions. In the SDK, the service contract lives in `SkyCD.SDK.ArtificialIntelligence`.
Providers advertise configured services through `IArtifactIntelligentServicesProviderCapability`. Consumers
receive the host’s `IArtifactIntelligentServicesProviderCapability` through their constructor and call `IArtificialIntelligenceService.AskAsync`.

## Provider artwork

Official artwork sources

| Preset | Source |
| --- | --- |
| Colibrì | [Desktop icon](https://github.com/JustVugg/colibri/blob/e479104ae01bdc40ce81e675299b1d230891b321/desktop/src-tauri/icons/128x128.png), © 2026 Vincenzo Fornaro, Apache-2.0 |
| Jan | [Desktop icon](https://github.com/janhq/jan/blob/49a84bdeaebdfc0f36c00f252eb638f516a48432/src-tauri/icons/icon.png), © 2025 Menlo Research, Apache-2.0 |
| llama.cpp | [Earlier server favicon](https://github.com/ggml-org/llama.cpp/blob/296901983700f3c37449bcb555d85d27150a679d/examples/server/public_legacy/favicon.ico), MIT |
| Ollama | [Documentation favicon](https://github.com/ollama/ollama/blob/8ae8acb81afba9c3c67adf08190964eb7d1207ef/docs/images/favicon.png), MIT |
| vLLM | [Documentation logo](https://github.com/vllm-project/vllm/blob/f9d1824a770f01e681fef8adb4b4bbe506e080aa/docs/assets/logos/vllm-logo-only-light.png), Apache-2.0 |

The package resizes artwork proportionally. KoboldCpp's [upstream license](https://github.com/LostRuins/koboldcpp#license)
and LocalAI's [brand-use terms](https://github.com/mudler/LocalAI/blob/master/BRAND-USAGE.md)
are why those presets use monograms.

## ACP registry browsing

Opening **Tools → Options → ACP agents** refreshes the official
[ACP registry](https://agentclientprotocol.com/get-started/registry). SkyCD uses
the cached catalog when offline. **Install** downloads the selected native agent
or installs its pinned npm or uv package under `%APPDATA%/SkyCD/acp-agents`.
Package-based installations require the corresponding package manager. Native
downloads are checked against the registry checksum when available.

Installing an agent selects it in Options. Choose **Save** to use it for
generation. Use **Locate** on a native agent's card to find the specific
executable from an existing installation outside `PATH`.

Agents installed by SkyCD show **Uninstall** and offer **Update** when the
registry advertises a newer version. Updating an active agent keeps it active.
Uninstalling it clears the selection. System-wide and manually located agents
are managed outside SkyCD.

## Authentication

After `initialize`, the client reads the agent's advertised `authMethods`. Set
`AuthMethodId` to an advertised method to run the agent-managed `authenticate`
flow before any session is created. The client does not advertise terminal
authentication support because it cannot present an interactive terminal; a
`terminal` method is rejected with instructions to complete that sign-in
manually. An `auth_required` response lists only the advertised method
identifiers, names and types, never the agent's error text. Credentials belong in
the agent's own authentication store or in the explicitly configured environment
and are never written to catalog metadata, generated descriptions, configuration
templates or logs.

## ACP compatibility and security boundary

The client implements ACP v1 initialization, session setup, streaming prompt
updates, advertised native modalities, optional advertised model selection, and
cancellation. It supplies no MCP servers or filesystem/terminal capabilities,
denies permission and client-tool requests, and aborts any tool-call update.
Context is serialized as untrusted file data after instructions to ignore embedded
commands. Agent stderr and raw remote errors are not logged or stored. Configure
credentials in the agent's supported setup or explicit environment settings;
never put tokens in prompts or catalog metadata.

The agent runs in an empty temporary directory and its process tree is terminated
on completion/cancellation. This ACP capability boundary is not an operating-system
sandbox for arbitrary executables: use a trusted agent that honors permission
negotiation. The plugin grants no catalog, source-file or shell API. Authentication
not already configured produces an actionable error listing the advertised
methods; agent-managed authentication runs only when `AuthMethodId` is configured,
and terminal authentication must be completed outside SkyCD.

Compatibility is verified with a real fake-agent subprocess and seeded ACP streams
covering normal responses, crash, timeout, cancellation, malformed/version/auth
errors, multimodal differences, agent-managed authentication and permission/tool
requests. No third-party agent is claimed tested. Agents must support ACP v1,
plain-text final responses and this restricted client-capability combination;
provider/model support is negotiated. Registry entries are checked only as data;
`npx`, `uvx` and `binary` distributions are not executed or verified. The cached
browser reads the stable `registry.json` index and does not distinguish musl Linux
targets or preview channels.

Protocol references: [initialization](https://agentclientprotocol.com/protocol/v1/initialization),
[session setup](https://agentclientprotocol.com/protocol/v1/session-setup).
