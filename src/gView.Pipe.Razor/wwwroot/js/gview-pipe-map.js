// The Map view of the item tabs (ADR 0051): Leaflet, bundled in lib/leaflet and loaded the first time a map opens.
// .NET sends one layer per port with GeoJSON features in 4326 whose property "i" is the index of their item;
// clicking a feature calls OnFeatureClick(port, index), and select() highlights the features of an item.

let leaflet;

function loadLeaflet() {
    if (window.L) {
        return Promise.resolve(window.L);
    }
    if (!leaflet) {
        const base = new URL('../lib/leaflet/', import.meta.url).href;
        leaflet = new Promise((resolve, reject) => {
            const css = document.createElement('link');
            css.rel = 'stylesheet';
            css.href = base + 'leaflet.css';
            document.head.appendChild(css);

            // the editor has the AMD loader of Monaco: with it Leaflet would register as a module instead of window.L
            const define = window.define;
            window.define = undefined;
            const script = document.createElement('script');
            script.src = base + 'leaflet.js';
            script.onload = () => {
                window.define = define;
                if (window.L) {
                    resolve(window.L);
                } else {
                    leaflet = null;
                    reject(new Error('Leaflet did not start from ' + script.src));
                }
            };
            script.onerror = () => {
                window.define = define;
                leaflet = null;
                reject(new Error('Leaflet could not be loaded from ' + script.src));
            };
            document.head.appendChild(script);
        });
    }
    return leaflet;
}

const maps = new WeakMap();
const highlight = { color: '#ffd600', fillColor: '#ffd600', weight: 4, opacity: 1, fillOpacity: 0.5 };

function styleOf(color) {
    return { color: color, fillColor: color, weight: 2, opacity: 0.9, fillOpacity: 0.25 };
}

function boundsOf(L, layers) {
    const bounds = L.latLngBounds([]);
    for (const layer of layers) {
        bounds.extend(layer.getBounds ? layer.getBounds() : layer.getLatLng());
    }
    return bounds;
}

function fit(map, bounds) {
    if (!bounds.isValid()) {
        map.setView([0, 0], 1);
    } else if (bounds.getNorthEast().equals(bounds.getSouthWest())) {
        map.setView(bounds.getCenter(), 16);
    } else {
        map.fitBounds(bounds, { padding: [20, 20], maxZoom: 18 });
    }
}

/**
 * Shows the layers in the element, replacing a map shown there before.
 * layers: [{ port, color, features: FeatureCollection as JSON text, boxes: [[minx, miny, maxx, maxy]] }]
 * basemaps: [{ name, url, attribution, maxZoom, subdomains }]
 */
export async function show(element, layers, basemaps, dotnet) {
    const L = await loadLeaflet();
    dispose(element);

    const map = L.map(element, { preferCanvas: true, worldCopyJump: true });
    const state = { map, features: new Map(), selected: [], observer: null };
    maps.set(element, state);

    const bases = {};
    for (const basemap of basemaps || []) {
        const options = { attribution: basemap.attribution || '', maxZoom: basemap.maxZoom || 19 };
        if (basemap.subdomains) {
            options.subdomains = basemap.subdomains;
        }
        bases[basemap.name || basemap.url] = L.tileLayer(basemap.url, options);
    }
    const first = Object.values(bases)[0];
    if (first) {
        first.addTo(map);
    }

    const overlays = {};
    const all = [];
    for (const layer of layers) {
        const group = L.featureGroup();
        const geojson = L.geoJSON(JSON.parse(layer.features), {
            style: () => styleOf(layer.color),
            pointToLayer: (feature, latlng) => L.circleMarker(latlng, { radius: 6 }),
            onEachFeature: (feature, shape) => {
                const key = layer.port + '\u0000' + feature.properties.i;
                shape._pipeColor = layer.color;
                if (!state.features.has(key)) {
                    state.features.set(key, []);
                }
                state.features.get(key).push(shape);
                shape.on('click', event => {
                    L.DomEvent.stopPropagation(event);
                    select(element, layer.port, feature.properties.i, false);
                    dotnet.invokeMethodAsync('OnFeatureClick', layer.port, feature.properties.i);
                });
            }
        });
        group.addLayer(geojson);
        for (const box of layer.boxes || []) {
            group.addLayer(L.rectangle([[box[1], box[0]], [box[3], box[2]]],
                { color: layer.color, weight: 2, dashArray: '6 4', fill: false, interactive: false }));
        }
        group.addTo(map);
        overlays[`<span style="color:${layer.color}">&#9632;</span> ${escapeHtml(layer.port)}`] = group;
        all.push(group);
    }

    if (Object.keys(bases).length > 1 || all.length > 1) {
        L.control.layers(Object.keys(bases).length > 1 ? bases : {}, overlays, { collapsed: false }).addTo(map);
    }
    L.control.scale({ imperial: false }).addTo(map);

    fit(map, boundsOf(L, all.filter(g => g.getLayers().length > 0)));

    // the element can be resized by the user or shown later in a tab
    state.observer = new ResizeObserver(() => map.invalidateSize());
    state.observer.observe(element);
}

/** Highlights the features of an item, e.g. when its row is clicked; zoom moves the map to them. */
export function select(element, port, index, zoom) {
    const state = maps.get(element);
    if (!state) {
        return;
    }
    for (const shape of state.selected) {
        shape.setStyle(styleOf(shape._pipeColor));
    }
    state.selected = state.features.get(port + '\u0000' + index) || [];
    for (const shape of state.selected) {
        shape.setStyle(highlight);
        shape.bringToFront();
    }
    if (zoom && state.selected.length > 0) {
        fit(state.map, boundsOf(window.L, state.selected));
    }
}

/** Scrolls a row of the table into view, e.g. after its feature was clicked. */
export function reveal(id) {
    document.getElementById(id)?.scrollIntoView({ block: 'nearest' });
}

export function dispose(element) {
    const state = maps.get(element);
    if (state) {
        state.observer?.disconnect();
        state.map.remove();
        maps.delete(element);
    }
}

function escapeHtml(text) {
    return String(text).replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);
}
