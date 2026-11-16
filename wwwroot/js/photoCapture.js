const maxBytes = 15 * 1024 * 1024;
const allowedTypes = new Set(["image/jpeg", "image/png", "image/webp"]);
const sessions = new WeakMap();

function session(video) {
    if (!sessions.has(video)) sessions.set(video, { stream: null, generation: 0, disposed: false, urls: new Set() });
    return sessions.get(video);
}

function cameraError(error) {
    switch (error.name) {
        case "NotAllowedError": return "Camera permission was denied. Allow access in your browser settings or upload a picture.";
        case "NotFoundError": return "No camera was found. Connect a webcam or upload a picture.";
        case "NotReadableError": return "The camera could not start. Close other apps using it and try again, or upload a picture.";
        case "OverconstrainedError": return "The selected camera is unavailable. Choose the default camera or upload a picture.";
        default: return "Could not start the camera. Try again or upload a picture.";
    }
}

export function stopCamera(video) {
    const state = session(video);
    state.generation++;
    state.stream?.getTracks().forEach(track => track.stop());
    state.stream = null;
    video.srcObject = null;
}

export async function startCamera(video, deviceId) {
    stopCamera(video);
    const state = session(video);
    const generation = state.generation;
    if (state.disposed) return "Camera page closed.";
    if (!globalThis.isSecureContext) return "Camera access requires HTTPS or localhost. You can still upload a picture.";
    if (!navigator.mediaDevices?.getUserMedia) return "This browser does not support live camera access. Upload a picture instead.";
    let stream;
    try {
        stream = await navigator.mediaDevices.getUserMedia({
            audio: false,
            video: deviceId ? { deviceId: { exact: deviceId } } : { facingMode: { ideal: "environment" } }
        });
        // Permission may be granted after navigation away from the camera page.
        if (state.disposed || generation !== state.generation || !video.isConnected) {
            stream.getTracks().forEach(track => track.stop());
            return "Camera request cancelled.";
        }
        state.stream = stream;
        video.srcObject = stream;
        await video.play();
        if (state.disposed || generation !== state.generation) return "Camera request cancelled.";
        return null;
    } catch (error) {
        stream?.getTracks().forEach(track => track.stop());
        if (generation === state.generation) stopCamera(video);
        return cameraError(error);
    }
}

export async function getCameras() {
    try {
        const devices = await navigator.mediaDevices.enumerateDevices();
        return devices.filter(device => device.kind === "videoinput")
            .map((device, index) => ({ deviceId: device.deviceId, label: device.label || `Camera ${index + 1}` }));
    } catch { return []; }
}

function preview(video, blob, name) {
    const state = session(video);
    if (state.disposed) return { photo: null, error: null };
    const url = URL.createObjectURL(blob);
    state.urls.add(url);
    return { photo: { url, name, size: blob.size }, error: null };
}

export async function capturePhoto(video) {
    const state = session(video);
    if (!state.stream?.active || !video.videoWidth || !video.videoHeight || video.readyState < 2) {
        return { photo: null, error: "Camera is not ready. Open the camera and wait for a live preview, then try again." };
    }
    try {
        const canvas = document.createElement("canvas");
        canvas.width = video.videoWidth;
        canvas.height = video.videoHeight;
        canvas.getContext("2d").drawImage(video, 0, 0);
        const blob = await new Promise(resolve => canvas.toBlob(resolve, "image/jpeg", 0.9));
        if (!blob || blob.size > maxBytes) throw new Error("Photo could not be captured.");
        return preview(video, blob, `jitdex-${Date.now()}.jpg`);
    } catch {
        return { photo: null, error: "Could not take this picture. Try again or upload a picture." };
    }
}

export async function createPreview(input, video) {
    const file = input.files?.[0];
    if (!file) return { photo: null, error: null };
    let temporaryUrl;
    try {
        if (!allowedTypes.has(file.type) || file.size === 0 || file.size > maxBytes) throw new Error("Invalid file.");
        temporaryUrl = URL.createObjectURL(file);
        const image = new Image();
        image.src = temporaryUrl;
        await image.decode();
        return preview(video, file, file.name);
    } catch {
        return { photo: null, error: "Choose a valid JPEG, PNG or WebP image up to 15 MB. Convert HEIC photos to a supported format first." };
    } finally {
        if (temporaryUrl) URL.revokeObjectURL(temporaryUrl);
        input.value = "";
    }
}

export function releasePreview(video, url) {
    URL.revokeObjectURL(url);
    session(video).urls.delete(url);
}

export function keepPreview(video, url) {
    const state = session(video);
    if (state.disposed || !state.urls.has(url)) throw new Error("Photo is no longer available.");
    state.urls.delete(url);
}

export function disposeCamera(video) {
    stopCamera(video);
    const state = session(video);
    state.disposed = true;
    state.urls.forEach(url => URL.revokeObjectURL(url));
    state.urls.clear();
}
