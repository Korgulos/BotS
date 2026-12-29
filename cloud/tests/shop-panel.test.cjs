const test = require('node:test');
const assert = require('node:assert/strict');
const shop = import('../swgoh_cloud/panel/shop.mjs');

const offer = {
 source_id:'source', shop:'SHIPMENTSHARD', itemId:'slot-1', refresh:'2000', purchased:false,
 reward:{type:'MATERIAL', definition:'gear_1', minQuantity:5},
 cost:{type:'CURRENCY', definition:'SHARD_CURRENCY', minQuantity:'100', maxQuantity:'100'},
};

test('cart uses current offer ordinals and groups exact totals by currency', async () => {
 const {cartKey, cartSummary} = await shop;
 const second = {...offer, itemId:'slot-2'};
 const third = {...offer, shop:'SHIPMENTPVE', cost:{...offer.cost, definition:'GRIND'}};
 const cart = new Map([offer, second, third].map(item => [cartKey(item), item]));
 const refreshed = [offer, second, third].map((item, ordinal) => ({...item, ordinal}));
 const result = cartSummary(cart, refreshed, 1000);
 assert.deepEqual([...result.totals], [['SHARD_CURRENCY', 200n], ['GRIND', 100n]]);
 assert.deepEqual(result.rows.map(row => row.offer.ordinal), [0, 1, 2]);
 assert.deepEqual([...result.gearStock], [['MATERIAL:gear_1', 15n]]);
});

test('missing, purchased, repriced and expired offers never contribute to cart totals', async () => {
 const {cartKey, cartSummary} = await shop;
 const cart = new Map([[cartKey(offer), offer]]);
 for (const current of [
  [], [{...offer, purchased:true}], [{...offer, source_id:'other'}],
  [{...offer, cost:{...offer.cost, minQuantity:'125', maxQuantity:'125'}}],
  [{...offer, reward:{...offer.reward, minQuantity:10}}],
  [{...offer, refresh:'3000'}],
 ]) {
  const {totals, rows, gearStock} = cartSummary(cart, current, 1000);
  assert.equal(totals.size, 0);
  assert.equal(gearStock.size, 0);
  assert.equal(rows[0].offer, null);
 }
 assert.equal(cartSummary(cart, [offer], 2000000).totals.size, 0);
});

test('favorites follow the reward across slots and are loaded per account', async () => {
 const {favoriteKey, loadFavorites, matchesSearch} = await shop;
 const key = favoriteKey(offer);
 assert.equal(favoriteKey({...offer, shop:'SHIPMENTGUILD', itemId:'different-slot'}), key);
 const saved = new Map([['bots.shop.favorites.first', JSON.stringify([key])]]);
 const storage = {getItem: name => saved.get(name)};
 assert.deepEqual([...loadFavorites(storage, 'first')], [key]);
 assert.equal(loadFavorites(storage, 'second').size, 0);
 assert.equal(matchesSearch('  shard GEAR_1 ', 'Shard Shop', offer.reward.definition), true);
 assert.equal(matchesSearch('shard missing', 'Shard Shop', offer.reward.definition), false);
});
