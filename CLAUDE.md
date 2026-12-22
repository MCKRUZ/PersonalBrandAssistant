# Personal Brand Assistant

## Overview
AI agent that manages all aspects of personal branding — social media posting, blog writing, content scheduling, and audience engagement.

## Stack
- **Backend:** .NET 10, C#, Minimal APIs or MediatR/CQRS
- **Frontend:** Angular 19, standalone components, NgRx signals
- **AI/LLM:** Claude API (Anthropic SDK), agent orchestration
- **Database:** TBD (likely SQL Server or PostgreSQL)
- **Deployment:** TBD

## Architecture
Early stage — architecture not yet defined. Use `/deep-project` to decompose requirements before implementation.

## Commands
- Backend: `dotnet build`, `dotnet test`, `dotnet run`
- Frontend: `npm install`, `ng serve`, `ng test`, `ng build`
- Full verify: `dotnet build && dotnet test && cd frontend && ng build`

## Code Style
Follow global rules in `~/.claude/rules/coding-style.md`:
- Immutable patterns everywhere (spread ops, records, `with` expressions)
- Small files (200-400 lines), organized by feature/domain
- Result<T> pattern for error handling in C#
- Reactive Forms + FluentValidation for input validation

## Task Approach
1. This project is in early ideation — prefer planning over premature implementation
2. When adding features, use `/deep-plan` for anything touching 3+ files
3. AI agent logic should be modular — each "capability" (social posting, blog writing, etc.) as an independent module
4. All LLM calls go through a central orchestration layer, never directly from controllers/components

## Security
- API keys and secrets: User Secrets (dev), Azure Key Vault (prod)
- Never store social media tokens in code — use encrypted storage
- Rate limit all public endpoints
- OAuth flows for social media integrations (Twitter/X, LinkedIn, etc.)

<!-- nexus:start -->
## Nexus Intelligence

*Auto-updated by Nexus — do not edit this section manually.*
*Last sync: 2026-07-17*

### Portfolio
| Project | Description | Tech |
|---------|------------|------|
| ai-video-producer | — | — |
| **personal-brand-assistant** (this) | — | — |
| project-avatar | — | — |
| matthewkruczek-ai | **matthewkruczek.ai** — static personal brand website for Matthew Kruczek (EY M… | — |
| _+37 inactive_ | — | — |

### Project Context
#### Deployment: Local Docker on Mac Mini
## PBA Deployment

- **Host:** Mac Mini (192.168.50.104) — ⚠ DHCP IP churns (was .189 → .103 → .104, 2026-06-27); hostname `Matthews-Mini`. Prefer th…
*Tags: deployment, docker, mac-mini, infrastructure, tailscale*

#### PBA External API for project-avatar
PBA exposes a key-guarded external API for trusted server-to-server consumers (project-avatar / Sage). Shipped on branch v2-rebuild (commit 9b74308, …
*Tags: api, integration, project-avatar, pba, external-api, api-key, mac-mini*

#### Deployment: Local Docker on Furious
## PBA Deployment

- **Host:** Furious (local machine)
- **Runtime:** Docker Compose
- **Branch deployed:** main
- **Last known deploy:** manual, nee…
*Tags: deployment, docker, furious, infrastructure*

#### Website Analytics: Google Search Console + GA4
## Website Analytics for matthewkruczek.ai

### Service Account Credentials
- **File:** `secrets/google-analytics-sa.json` (gitignored)
- **Email:** …
*Tags: analytics, google-search-console, ga4, matthewkruczek-ai, seo, website-stats*

### Context from project-avatar
#### Mac Mini SSH & Infrastructure
## Mac Mini (PRIMARY — Sage lives here)

- **Host:** 192.168.50.104
- **SSH:** `ssh matthewkruczek@192.168.50.104`
- **Hostname:** `Matthews-Mini` (u…
*Tags: infrastructure, ssh, mac-mini, deployment, neo4j, docker, pba*

#### Langfuse Observability Keys (project-avatar)
## Langfuse for project-avatar

project-avatar reuses the **shared bablyon Langfuse keys** stored in Nexus config (`~/.nexus/config.json` → `langfuse…
*Tags: langfuse, observability, credentials, mac-mini, infrastructure, project-avatar*

#### System AI Discord Bot Token
Discord bot token for the **system-ai** persona (the Dungeon Crawler Carl System AI, deployed as Matt's alternate assistant alongside Sage on the Mac…
*Tags: credentials, discord, discord-token, system-ai, mac-mini, deployment*

#### Civitai API Key
## Civitai API Key

**Key:** removed. It was exposed in this public repo and is being revoked. Store the replacement in the DevSecrets vault (`DevSecret:CIVITAI_API_KEY`), never here.

**Use:** Civitai model downloads via API (`https://civitai.com/api/download/models/{…
*Tags: civitai, api-key, credentials, download, lora*

#### VoiceBox TTS — Sage Voice Generation (Jennifer Garner Clone)
## VoiceBox TTS for Sage

**App:** `C:\Users\kruz7\AppData\Local\Voicebox\voicebox.exe` (desktop app, auto-starts server)
**API:** `http://127.0.0.1:…
*Tags: voicebox, tts, voice-clone, jennifer-garner, sage-voice, api, furious*

### Recorded Decisions
- **[workflow]** Use git commit trails with structured review documentation for each section
  > Workflow creates section-specific code review interview files and commits with detailed messages documenting review findings and architectural decisions
- **[workflow]** Use project memory files (project_v2_rebuild_status.md, MEMORY.md) to track mul…
  > Enables continuation of long-running projects across multiple Claude sessions by maintaining human-readable status and next steps
- **[integration]** Integrate FreshRSS for content aggregation
  > Enables RSS feed integration capabilities within the idea bank feature
- **[security]** Use environment-variable-injected secrets for production Docker Compose (e.g., …
  > Keeps credentials out of version control; enables safe prod deployment without repo changes
- **[security]** Use keyed DI services (IServiceProvider.GetRequiredKeyedService) for platform-s…
  > Allows runtime platform selection (YouTube, Instagram, TikTok) without switch statements or factory overhead; enforced by type safety

### Active Conflicts
- [medium] personal-brand-assistant routes DraftContent to OpenRouter (default) but matthewkruczek-ai's APIM policy enforces Anthropic Claude v2 gating — if these projects share blog publishing infrastructure, the routing abstraction (ISidecarClient) must be extended to support separate Anthropic-gated and OpenRouter-gated backends.
- [high] jarvis-stack explicitly replaces Claude CLI with OpenRouter API (Gemini + GPT only, no Anthropic models), directly contradicting personal-brand-assistant's strategy to use headless Claude Code with CLAUDE_CODE_OAUTH_TOKEN subscription auth — if these projects share a monorepo or common CI/CD, the LLM routing strategy must be reconciled.
- [high] personal-brand-assistant publishes via matt-kruczek-blog-writer skill while matthewkruczek-ai maintains same skill for direct article publishing — both projects share the same skill context and editorial memory files, risking content duplication and conflicting publication status if not synchronized.
- [medium] personal-brand-assistant uses SignalR for real-time feed notifications while jarvis-stack enforces OpenRouter API (no Anthropic models) — if personal-brand-assistant's notifications embed LLM calls, the tiered model strategy incompatibility creates maintenance friction in shared deployment.

> **Cross-project rule**: Before making decisions that affect shared concerns (APIs, auth, data formats, deployment) or asking the user for server/SSH/infrastructure details, run `nexus_query` to check for existing decisions, notes, and conflicts across the portfolio.
> When the user says "save to nexus" or you learn something worth preserving across sessions (project identity, key entities, architecture decisions, cross-project relationships), call `nexus_note` with `action: "set"` and a descriptive `title`.

*[Nexus: `nexus_query` to search | `nexus_note` to save | `nexus_decide` to record decisions]*
<!-- nexus:end -->
