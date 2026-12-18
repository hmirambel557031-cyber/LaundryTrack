window.laundryTrack = {
    print: function () {
        window.print();
    },
    downloadBase64: function (fileName, base64) {
        const binary = atob(base64);
        const bytes = new Uint8Array(binary.length);
        for (let i = 0; i < binary.length; i++) bytes[i] = binary.charCodeAt(i);
        const url = URL.createObjectURL(new Blob([bytes], { type: "application/pdf" }));
        const link = document.createElement("a");
        link.href = url;
        link.download = fileName;
        document.body.appendChild(link);
        link.click();
        link.remove();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
    },
    maps: (function () {
        const pickers = new Map();
        let scriptPromise = null;
        let loadedKey = null;

        function loadGoogleMaps(apiKey) {
            if (!apiKey) return Promise.resolve(false);
            if (window.google && window.google.maps && window.google.maps.places && loadedKey === apiKey) {
                return Promise.resolve(true);
            }
            if (scriptPromise && loadedKey === apiKey) return scriptPromise;

            loadedKey = apiKey;
            scriptPromise = new Promise((resolve) => {
                const existing = document.querySelector("script[data-lt-gmaps='true']");
                if (existing) existing.remove();

                window.__ltGoogleMapsInit = () => resolve(true);
                const script = document.createElement("script");
                script.dataset.ltGmaps = "true";
                script.async = true;
                script.defer = true;
                script.src = `https://maps.googleapis.com/maps/api/js?key=${encodeURIComponent(apiKey)}&libraries=places&callback=__ltGoogleMapsInit`;
                script.onerror = () => resolve(false);
                document.head.appendChild(script);
            });
            return scriptPromise;
        }

        function reverseGeocode(geocoder, lat, lng, dotNetRef, placeId) {
            if (!geocoder) {
                dotNetRef.invokeMethodAsync("HandleMapPlaceSelected", `${lat.toFixed(6)}, ${lng.toFixed(6)}`, lat, lng, placeId || null);
                return;
            }
            geocoder.geocode({ location: { lat, lng } }, (results, status) => {
                const address = status === "OK" && results && results[0]
                    ? results[0].formatted_address
                    : `${lat.toFixed(6)}, ${lng.toFixed(6)}`;
                const resolvedPlaceId = status === "OK" && results && results[0]
                    ? results[0].place_id
                    : (placeId || null);
                dotNetRef.invokeMethodAsync("HandleMapPlaceSelected", address, lat, lng, resolvedPlaceId);
            });
        }

        return {
            initPicker: async function (containerId, inputId, apiKey, lat, lng, dotNetRef) {
                if (!apiKey) return false;
                const ok = await loadGoogleMaps(apiKey);
                const container = document.getElementById(containerId);
                const input = document.getElementById(inputId);
                if (!ok || !container || !window.google?.maps) return false;

                const hasCoords = typeof lat === "number" && typeof lng === "number";
                const center = hasCoords ? { lat, lng } : { lat: 14.5995, lng: 120.9842 };
                const map = new google.maps.Map(container, {
                    center,
                    zoom: hasCoords ? 16 : 12,
                    mapTypeControl: false,
                    streetViewControl: false,
                    fullscreenControl: false
                });

                const marker = new google.maps.Marker({
                    map,
                    position: center,
                    draggable: true,
                    visible: hasCoords
                });

                const geocoder = new google.maps.Geocoder();

                const movePin = (newLat, newLng, address, placeId) => {
                    const pos = { lat: newLat, lng: newLng };
                    marker.setPosition(pos);
                    marker.setVisible(true);
                    map.panTo(pos);
                    if (map.getZoom() < 15) map.setZoom(15);
                    if (address) {
                        dotNetRef.invokeMethodAsync("HandleMapPlaceSelected", address, newLat, newLng, placeId || null);
                    } else {
                        reverseGeocode(geocoder, newLat, newLng, dotNetRef, placeId);
                    }
                };

                map.addListener("click", (e) => {
                    if (!e.latLng) return;
                    movePin(e.latLng.lat(), e.latLng.lng(), null, null);
                });

                marker.addListener("dragend", (e) => {
                    if (!e.latLng) return;
                    movePin(e.latLng.lat(), e.latLng.lng(), null, null);
                });

                if (input && google.maps.places?.Autocomplete) {
                    const autocomplete = new google.maps.places.Autocomplete(input, {
                        fields: ["formatted_address", "geometry", "name", "place_id"]
                    });
                    autocomplete.addListener("place_changed", () => {
                        const place = autocomplete.getPlace();
                        if (!place.geometry?.location) return;
                        const pLat = place.geometry.location.lat();
                        const pLng = place.geometry.location.lng();
                        const label = place.formatted_address || place.name || input.value;
                        movePin(pLat, pLng, label, place.place_id || null);
                    });
                }

                pickers.set(containerId, { map, marker, geocoder, movePin });
                return true;
            },
            geocodeAddress: async function (containerId, address, dotNetRef) {
                const state = pickers.get(containerId);
                if (!state?.geocoder || !address) return false;
                return new Promise((resolve) => {
                    state.geocoder.geocode({ address }, (results, status) => {
                        if (status === "OK" && results && results[0]?.geometry?.location) {
                            const loc = results[0].geometry.location;
                            state.movePin(loc.lat(), loc.lng(), results[0].formatted_address, results[0].place_id);
                            resolve(true);
                        } else {
                            resolve(false);
                        }
                    });
                });
            },
            useCurrentLocation: function (containerId, dotNetRef) {
                return new Promise((resolve) => {
                    if (!navigator.geolocation) {
                        resolve("Geolocation is not supported in this browser.");
                        return;
                    }
                    navigator.geolocation.getCurrentPosition(
                        (pos) => {
                            const lat = pos.coords.latitude;
                            const lng = pos.coords.longitude;
                            const state = pickers.get(containerId);
                            if (state?.movePin) {
                                state.movePin(lat, lng, null, null);
                            } else {
                                dotNetRef.invokeMethodAsync("HandleMapPlaceSelected", `${lat.toFixed(6)}, ${lng.toFixed(6)}`, lat, lng, null);
                            }
                            resolve("");
                        },
                        () => resolve("Unable to access your current location. Check browser location permissions."),
                        { enableHighAccuracy: true, timeout: 10000 }
                    );
                });
            },
            disposePicker: function (containerId) {
                pickers.delete(containerId);
            }
        };
    })()
};

window.laundryTrack.desktopLocationPicker = (function () {
    const pending = new Map();
    const webView = window.chrome && window.chrome.webview;

    if (webView) {
        webView.addEventListener("message", event => {
            const message = event.data;
            if (!message || message.type !== "location-picker-result" || !message.requestId) return;

            const resolve = pending.get(message.requestId);
            if (!resolve) return;
            pending.delete(message.requestId);
            resolve(message);
        });
    }

    return {
        open: function (payload) {
            if (!webView) {
                return Promise.resolve({
                    error: "The Google Maps location picker is available in the LaundryTrack desktop app."
                });
            }

            const requestId = crypto.randomUUID();
            return new Promise(resolve => {
                const timeout = setTimeout(() => {
                    pending.delete(requestId);
                    resolve({ error: "The location picker did not respond. Close it and try again." });
                }, 300000);

                pending.set(requestId, message => {
                    clearTimeout(timeout);
                    resolve(message);
                });

                webView.postMessage({
                    type: "open-location-picker",
                    requestId,
                    payload
                });
            });
        }
    };
})();

// Enter advances through modal form fields instead of submitting before the
// user has finished entering a record.
document.addEventListener("keydown", event => {
    if (event.key !== "Enter" || event.isComposing) return;
    const modal = event.target.closest?.(".modal-card");
    if (!modal) return;
    if (event.target.matches("textarea, button, [role='option'], input[type='checkbox'], input[type='radio'], input[type='file'], input[type='submit'], input[type='button']")) return;
    // Allow selecting Google Places Autocomplete items with Enter
    if (document.querySelector(".pac-container .pac-item-selected")) return;

    const fields = [...modal.querySelectorAll("input:not([type='hidden']), select, textarea, [contenteditable='true']")]
        .filter(field => !field.disabled && field.tabIndex !== -1 && field.getClientRects().length > 0);
    const currentIndex = fields.indexOf(event.target);
    if (currentIndex < 0) return;

    const nextField = fields[currentIndex + 1];
    const advance = () => {
        if (nextField) {
            nextField.focus();
            if (nextField instanceof HTMLInputElement && nextField.type !== "number") nextField.select();
        } else {
            modal.querySelector(".btn-primary")?.focus();
        }
    };

    // Let native selects commit their highlighted choice before advancing.
    if (event.target instanceof HTMLSelectElement) setTimeout(advance, 0);
    else {
        event.preventDefault();
        advance();
    }
});
