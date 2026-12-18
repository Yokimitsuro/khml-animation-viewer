// Data loading + label lookup for the animation database.

async function getJson(file) {
  const r = await fetch(file);
  if (!r.ok) throw new Error(file + ' not found');
  return r.json();
}

// The model list is required; gesture labels are optional.
export async function loadData() {
  const [db, manifest] = await Promise.all([
    getJson('anim_db.json').catch(() => ({})),
    getJson('anim_manifest.json'),
  ]);
  return { db, manifest };
}

// Resolve a clip name to its DB record (handles _SEQ sub-sequences), with a fallback.
export function clipInfo(db, name) {
  const rec = db[name] || db[name.replace(/_SEQ\d+$/, '')];
  return rec || { gesture: name.replace(/^A_[a-z0-9]+_/i, ''), type: 'body', source: 'none' };
}

export const CATEGORY_LABELS = {
  player: 'Player', enemy: 'Enemies', custom_npc: 'Custom NPC', npc: 'NPCs', wep: 'Weapons',
  outfit: 'Outfit parts', hair: 'Hair', face: 'Faces', accessory: 'Accessories',
};
export const CATEGORY_ORDER = ['player', 'enemy', 'custom_npc', 'npc', 'wep', 'outfit', 'hair', 'face', 'accessory'];
