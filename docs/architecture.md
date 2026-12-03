# Architecture decision record 001 — a private studio and a separate world runtime

The first release targets one self-hosted organization or household on a single machine. Each account can own multiple cats and dogs. All identity creation starts with a photograph. Master artwork and subsequent generations require review. Pets never acquire levels or points.

## Components

The same-origin web studio uses browser ES modules and a FastAPI service. The service authenticates each request, owns SQLite transactions, stores media outside the web root and streams authorized files. Source media, normalized images and downloadable packages are permanent until their owner deletes the pet. A separate Python worker consumes durable jobs. Only that worker needs official model credentials. The built-in development image tool instead feeds the authenticated import path. Both paths produce reviewable versions.

The Unity client consumes approved animation manifests, verifies downloaded assets and animates sprites independently of model inference. A pet can exist without generated artwork. Its world representation requires an approved, playable action. Natural behavior simulates animal movement.

## Household routine simulation

Each resident owns its random generator, short activity history, accumulated activity and UTC deadlines. The native simulation samples from species weights adjusted by recent needs and local circadian rhythms. A decision selects an intent. The path planner reserves a reachable interaction point and the animation player confirms arrival and pose before the simulation samples a holding time. The same event model advances persisted state when the world is reopened. The backend stores a checkpoint per pet, separately from layout membership, and applies the world's existing optimistic concurrency control to both.

## Storage and deployment

SQLite WAL and local media storage keep installation and consistent backups manageable at single-host scale. API and worker share one durable volume. Increasing worker concurrency still shares the same database writer. A multi-host installation would require a database and shared object storage with appropriate locking. Staging files and committed version metadata keep publication separate from expensive generation.

## Contracts

HTTP routes reside under /api. Browser sessions use a same-origin cookie. Native clients authenticate with a bearer token. Requests derive owner identity from the session. All edits to a pet, asset download, review, and world membership require ownership checks. The backend serves the web application directly. OpenAPI describes each installed build at /api/docs.

The worker asks a versioned prompt library for photo analysis and pose instructions, then passes real images to the provider. The asset processor reads static grids or timed GIFs, normalizes to a common coordinate system and emits PNG frames, an atlas, GIF, JSON playback metadata and a quality report. A common baseline preserves relative jump height. Approved versions are selectable without a Unity rebuild.
