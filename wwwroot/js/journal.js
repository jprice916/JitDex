export function speak(text, rate) {
    if (!("speechSynthesis" in window) || !("SpeechSynthesisUtterance" in window)) return false;
    stopSpeaking();
    const utterance = new SpeechSynthesisUtterance(text);
    utterance.lang = "en";
    utterance.rate = rate;
    window.speechSynthesis.speak(utterance);
    return true;
}

export function stopSpeaking() {
    window.speechSynthesis?.cancel();
}
