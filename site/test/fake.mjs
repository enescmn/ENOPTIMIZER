export class FakeStore {
  m = new Map();
  async get(k, o) { const v = this.m.get(k); return v === undefined ? null : o?.type === "json" ? JSON.parse(v) : v; }
  async set(k, v) { this.m.set(k, v); }
  async setJSON(k, v) { this.m.set(k, JSON.stringify(v)); }
  async delete(k) { this.m.delete(k); }
  async list({ prefix }) { return { blobs: [...this.m.keys()].filter(k => k.startsWith(prefix)).map(key => ({ key })) }; }
}
