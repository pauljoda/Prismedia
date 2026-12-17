---
sidebar_position: 4
title: API & Jobs
description: HTTP route conventions and background work ownership.
---

# API & Jobs

The .NET backend owns all server behavior.

## HTTP API

API routes live in `apps/backend/src/Prismedia.Api/Endpoints` and are exposed
under Prismedia-owned `/api/*` paths. Video planning, source streaming, HLS,
trickplay, and playback-session reporting live under `/api/playback`.

The Svelte frontend should call the API through:

- generated OpenAPI clients in `apps/web-svelte/src/lib/api/generated`
- hand-written wrappers in `apps/web-svelte/src/lib/api/prismedia.ts` only when
  generation has not caught up yet

Do not add `apps/web-svelte/src/routes/api` handlers.

### Picture adjustments

`GET /api/entities/{entityId}/visual-filters` resolves a shared picture profile.
The response includes the item's `own` settings, its nearest `inherited` profile,
the `effective` winner, and `canEdit`. An episode inherits from its season and then
its series. Episodes directly under a series inherit from that series. Images
inherit from their parent gallery. Movies and standalone videos use their own
profile. A more specific profile replaces the entire inherited one.

Administrators can `PUT` all six integer adjustments together. `hue` is in degrees
from −180 to 180. `shadows`, `brightness`, `contrast`, `saturation`, and `warmth`
range from −100 to 100. Saving six zeroes explicitly requests the original picture.
`DELETE` removes the local override and restores inheritance. A viewer's temporary
bypass stays on the client. The server leaves source files untouched.

For a series, season, or gallery, append `/sources` to the GET route to page through
visible preview items with source files. Use `search`, `offset`, and `limit`
(default 30, maximum 100). A source's `hasOverride` flags a closer profile,
including an intervening season. Keep writes addressed to the item being edited
when changing preview sources. Both reads and writes respect library access and
the viewer's `hideNsfw` setting.

## Jobs

Long-running media work belongs in `apps/backend/src/Prismedia.Worker` and shared
.NET application/infrastructure services. Job state is represented in the
database through Prismedia-owned tables such as `job_runs`.

Do not add a TypeScript worker, a second queue runtime, or `@prismedia/app-core`
queue helpers.
