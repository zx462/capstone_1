# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

Unity 6 AR application for indoor lost item management. Users can photograph lost items for AI recognition and registration, then use AR navigation with a guide character to find them.

## Tech Stack

- **Unity 6** (productName: capstone_1)
- **Universal Render Pipeline (URP)** 17.0.3
- **AR Foundation** 6.0.1 with ARKit 6.0.1 for iOS
- **XR Management** 4.4.0
- **NavMesh AI Navigation** 2.0.4 for pathfinding
- **TextMeshPro** 3.0.9 for UI text
- **NativeCamera** (via git package) for device camera access
- **Pcx** (Keijiro's point cloud library) for PLY file rendering
- **Backend**: FastAPI server via ngrok tunnel

## Build Commands

Open project in Unity Hub (Unity 6), then:
- **Play Mode**: Ctrl+P / Cmd+P
- **Build iOS**: File > Build Settings > iOS > Build
- Target: iOS 13.0+, iPhone

## Architecture

### UI Flow (3-panel system managed by UIManager)
```
Main Panel (kitFind.unity)          Detail Panel                    Register Panel
┌─────────────────────────┐   ┌─────────────────────────┐   ┌─────────────────────────┐
│ MainListController      │──→│ DetailViewController    │   │ RegisterViewController  │
│ - Category/color filter │   │ - View/Edit/Delete item │   │ - Photo capture form    │
│ - Grid of CardController│   │ - AR Nav button         │   │ - AI recognition result │
│ - Pull from /objects    │   │ - Scene switch          │   │ - Submit to /register   │
└─────────────────────────┘   └─────────────────────────┘   └─────────────────────────┘
                                        │
                                        ▼
                               AR Navigation Scene
                               (SampleScene.unity)
                              ┌─────────────────────────┐
                              │ NavigationManager       │
                              │ + GuideController       │
                              │ + XR Origin positioning │
                              │ + NavMeshAgent          │
                              └─────────────────────────┘
```

### Server Communication (ServerConnector.cs)
All API calls use coroutines with callbacks. Current server URL configured via ngrok tunnel.

| Endpoint | Method | Purpose |
|----------|--------|---------|
| `/analyze` | POST | Image upload for AI recognition (returns label, colors, anchor position, prefix) |
| `/register` | POST | Save item with position data |
| `/objects` | GET | Fetch all visible items |
| `/objects/{id}` | PUT | Update item description |
| `/objects/{id}` | DELETE | Remove item |
| `/objects/{id}/visibility` | PATCH | Hide item (mark as recovered) |

### Data Models (defined in ServerConnector.cs)
```csharp
ObjectItem {
    id, user_name, image_path, object_label,
    object_colors (List<string>), description,
    anchor_x/y/z, created_at
}

RegisterRequest {
    user_name, image_url, object_label, object_colors,
    anchor_x/y/z, visibility, description, prefix
}
```

### AR Navigation System
- **NavigationData**: Static class for passing target position between scenes
- **NavigationManager**: Positions XR Origin to match real-world location, spawns NavMeshAgent
- **GuideController**: Animated dog character that follows NavMesh path, waits if user falls behind, handles NavMeshLinks, triggers recovery popup on arrival
- **ColmapToUnityTransformer**: Converts COLMAP photogrammetry coordinates to Unity world space using calibrated transform (8-point calibration)

### Scene Structure
- `Assets/Scenes/kitFind.unity` - Main UI scene (item list, registration)
- `Assets/Scenes/SampleScene.unity` - AR navigation scene

## Code Patterns

- Korean comments throughout codebase
- User name hardcoded as `FIXED_USER_NAME = "User_2"` in ServerConnector
- ngrok header `ngrok-skip-browser-warning: true` required for all API calls
- Coroutine-based async with `Action<T>` callback patterns
- All UI text uses TextMeshPro (TMPro namespace)
- Scene transitions via `SceneManager.LoadScene()`
