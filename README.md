# JitDex

.NET 10 standalone Blazor WebAssembly prototype with a responsive field-journal UI: ivory, forest green, serif headings and local vector illustrations. No Azure resources or AI credentials are required.

## Run

Install the .NET 10 SDK, then:

```powershell
dotnet restore
dotnet run
```

Open the localhost URL printed by the app. For the HTTPS profile, trust the local development certificate (`dotnet dev-certs https --trust`) and run `dotnet run --launch-profile https`.

## Photo capture

Go to `/camera` and choose **Open camera**. The browser requests video-only access (no microphone), preferring a rear camera when available and accepting desktop webcams. If multiple cameras are available, use the Camera selector. Choose **Take picture** to capture a JPEG, then **Keep photo** to add it to the session collection, download a copy or retake. The camera stops after capture/upload, when explicitly stopped, and when leaving the camera page, including when permission is granted after navigation away.

Live camera access requires HTTPS or localhost and browser/OS permission. Permission denial, no camera, busy hardware, unsupported browsers and insecure origins show an error with an upload fallback. Physical mobile testing needs a trusted HTTPS origin. Devices without a usable camera can still upload photos.

The separate file input supports JPEG, PNG and WebP up to 15 MB, validated by MIME type, nonzero size and browser decoding. HEIC is not supported. Photo data remains in browser object URLs; image bytes are not uploaded or sent through .NET interop. Replacement and navigation release unkept URLs. Keeping transfers an image URL to the in-memory journal so it remains available across app navigation. Kept images are released by the browser when the document unloads. Cancelling selection leaves the previous preview intact. Reloading loses the photo unless downloaded.

## Routes from the low fidelity PDF

| Screen | Route |
| --- | --- |
| Landing/title | `/` |
| Signup | `/signup` |
| Login | `/login` |
| All Jits / collection | `/jits` |
| Specific Jit | `/jits/{id}` |
| Camera | `/camera` |
| Leaderboard (linked from collection) | `/leaderboard` |
| Account | `/account` |
| Settings (account link) | `/account/settings` |
| Stats (account link) | `/account/stats` |

The shared navigation is Collection / Capture / Account, matching the PDF structure. It appears at the bottom on mobile and in the header on desktop. Collection has separate My sightings and Examples views, search and individual detail pages. Examples use local SVG illustrations and fixed demo descriptions, never simulated AI results. Real captures are labelled unidentified and remain only in this tab until refresh or close.

Login/signup forms are explicitly labelled design previews. They validate input but do not authenticate, register, transmit or persist credentials. Account settings change text size, contrast and description reading speed for this tab; stats count only real session sightings. Leaderboard examples are explicitly fictional. Example detail pages offer browser text-to-speech. Azure/database/AI/Docker integration is deferred.

## Azure later

This client can be deployed as static assets (published `wwwroot`). Configure the chosen host to serve `index.html` for client-side routes such as `/camera` and `/account/settings`. Hosting has not been provisioned or selected yet. Use trusted HTTPS for phone testing; a phone cannot use your PC's localhost address or automatically trust its development certificate.

Azure database access must go through a future authenticated .NET backend API. Never put database connection strings or service secrets in this WebAssembly project: browser assets are public. Database type, photo storage, authentication and API hosting remain undecided. No Azure services or credentials are required for capture.

## Automated checks

Run `node --test tests/photoCapture.test.mjs` (Node.js 18+). These use mocked browser media APIs to cover webcam constraints, camera switching, permission/device failures, delayed permission after navigation, capture cleanup and invalid uploads. They do not replace physical browser/device testing.

## Manual checks

- On desktop, Open camera, allow webcam access, capture, download, retake and stop.
- On a phone/tablet, check rear camera preference, camera selection where available, and portrait/landscape layouts.
- Deny permission or disconnect the camera; confirm a useful error and working upload fallback.
- Navigate away while the camera is on (also while permission is pending); verify the camera is released.
- Upload valid, empty, corrupt, unsupported and over-15-MB files; invalid files preserve the current photo.
- Clear and select the same photo again; cancel a selection; confirm existing preview remains.
- Check all documented routes, small-screen controls and desktop layout.

## UI verification

Check the landing, login/signup validation, collection empty state and Examples view, search, example details and Listen, capture/upload -> Keep photo -> collection -> detail -> download, settings (larger text/contrast), stats, and example leaderboard. Confirm kept images survive navigation but not refresh. Check 375px phone and desktop layouts, keyboard focus and navigation.
