export const favoriteKey = offer => JSON.stringify([offer.reward?.type, offer.reward?.definition]);
export const cartKey = offer => JSON.stringify([offer.source_id, offer.shop, offer.itemId]);

export function loadFavorites(storage, account) {
 if (!account) return new Set();
 try {
  const saved = JSON.parse(storage.getItem('bots.shop.favorites.' + account));
  return new Set(Array.isArray(saved) ? saved.filter(key => typeof key === 'string') : []);
 } catch {
  return new Set();
 }
}

export function matchesSearch(query, ...fields) {
 const terms = query.trim().toLowerCase().split(/\s+/);
 const text = fields.join(' ').toLowerCase();
 return terms.every(term => text.includes(term));
}

export function fixedPrice(offer) {
 const {type, definition, minQuantity, maxQuantity} = offer.cost ?? {};
 const price = String(minQuantity ?? '');
 if (type !== 'CURRENCY' || !definition || !/^\d+$/.test(price) || BigInt(price) === 0n) return null;
 if (maxQuantity != null && String(maxQuantity) !== price) return null;
 return BigInt(price);
}

export function gearOfferKey(offer) {
 const {type, definition} = offer.reward ?? {};
 return (type === 'EQUIPMENT' || type === 'MATERIAL') && definition ? type + ':' + definition : '';
}

export function canAddToCart(offer, now = Date.now()) {
 const refresh = Number(offer.refresh) * 1000;
 return !offer.purchased && Number.isFinite(refresh) && refresh > now && fixedPrice(offer) !== null;
}

function gearOfferQuantity(offer) {
 const {minQuantity, maxQuantity} = offer.reward ?? {};
 const quantity = Number(minQuantity);
 return Number.isSafeInteger(quantity) && quantity > 0 &&
  (maxQuantity == null || Number(maxQuantity) === quantity) ? BigInt(quantity) : 0n;
}

export function availableGearOffers(offers, now = Date.now()) {
 const indexed = new Map();
 for (const offer of offers) {
  const key = gearOfferKey(offer);
  if (!key || !offer.shop || offer.purchased !== false || !canAddToCart(offer, now) || !gearOfferQuantity(offer)) continue;
  if (!indexed.has(key)) indexed.set(key, []);
  indexed.get(key).push(offer);
 }
 return indexed;
}

function offerTerms(offer) {
 const {reward, cost} = offer;
 return JSON.stringify([
  favoriteKey(offer), reward?.minQuantity, reward?.maxQuantity, reward?.mod,
  cost?.type, cost?.definition, cost?.minQuantity, cost?.maxQuantity, Number(offer.refresh),
 ]);
}

export function cartSummary(cart, offers, now = Date.now()) {
 const currentOffers = new Map(offers.map(offer => [cartKey(offer), offer]));
 const totals = new Map();
 const gearStock = new Map();
 const rows = Array.from(cart, ([key, saved]) => {
  const offer = currentOffers.get(key);
  if (!offer || !canAddToCart(offer, now) || offerTerms(offer) !== offerTerms(saved)) return {key, saved, offer:null};
  totals.set(offer.cost.definition, (totals.get(offer.cost.definition) ?? 0n) + fixedPrice(offer));
  const gear = gearOfferKey(offer);
  const quantity = gearOfferQuantity(offer);
  if (gear && quantity && offer.purchased === false) gearStock.set(gear, (gearStock.get(gear) ?? 0n) + quantity);
  return {key, saved, offer};
 });
 return {rows, totals, gearStock};
}
