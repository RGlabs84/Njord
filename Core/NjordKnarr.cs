using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace Njord.Core
{
    /// <summary>Marks a finished Trailership (the Knarr). On the prefab, so every instance carries it.</summary>
    public class NjordKnarrMark : MonoBehaviour
    {
    }

    /// <summary>
    /// Finishes vanilla's Trailership as the Knarr, Njord's merchant ship.
    ///
    /// Valheim ships a "Trailership" prefab that no piece table offers: a Longship given a trader's deck (tent
    /// awnings, a lamp, crates, barrels, a row of shields) and then left. In 1.0.21 its hull has no mesh, its mast
    /// and figurehead have no material, its sail is a pre-1.0 Unity Cloth that was never moved to MagicaCloth, and
    /// its helm has no attach point (taking the helm throws). See TRAILERSHIP-PLAN.md section 1 for the survey.
    ///
    /// Patching those holes one by one would mean rebuilding a MagicaCloth sail by hand. The Trailership is a
    /// Longship underneath, so the Knarr is built the other way round: a copy of the working Longship, carrying
    /// the Trailership's own merchant deck. The copy keeps the name "Trailership", so its network hash is the
    /// vanilla one and a Trailership already saved in a world loads as a Knarr.
    ///
    /// Built once per process (the prefabs behind ZNetScene outlive it) and swapped into each new ZNetScene.
    /// </summary>
    public static class NjordKnarr
    {
        public const string PrefabName = "Trailership";
        private const string DonorName = "VikingShip";

        public const string NameToken = "njord_knarr";
        public const string DescriptionToken = "njord_knarr_description";

        private static GameObject _prefab;
        private static GameObject _holder;
        private static bool _buildFailed;

        public static GameObject Prefab => _prefab;

        public static bool Enabled => NjordConfig.Knarr_Enable == null || NjordConfig.Knarr_Enable.Value;

        public static bool IsKnarr(Component c) => c != null && c.GetComponentInParent<NjordKnarrMark>() != null;

        public static bool IsKnarr(Ship ship) => ship != null && ship.GetComponent<NjordKnarrMark>() != null;

        // ─────────────────────────────────────────────────────────────
        // REGISTRATION
        // ─────────────────────────────────────────────────────────────

        /// <summary>From a ZNetScene.Awake postfix on every peer: a client needs the finished prefab as much as the
        /// server does, since every client builds its own instance from the hash in the ZDO.</summary>
        public static void EnsureRegistered(ZNetScene scene)
        {
            if (scene == null || !Enabled)
                return;

            try
            {
                if (_prefab == null && !_buildFailed)
                {
                    _prefab = Build(scene);
                    _buildFailed = _prefab == null;
                }

                if (_prefab == null)
                    return;

                Swap(scene, _prefab);
                AddToHammer();
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Knarr] Could not register the Knarr: {e}");
            }
        }

        private static void Swap(ZNetScene scene, GameObject prefab)
        {
            int hash = PrefabName.GetStableHashCode();

            int index = scene.m_prefabs.FindIndex(p => p != null && p.name == PrefabName);
            if (index >= 0)
                scene.m_prefabs[index] = prefab;
            else
                scene.m_prefabs.Add(prefab);

            var named = (Dictionary<int, GameObject>)AccessTools.Field(typeof(ZNetScene), "m_namedPrefabs").GetValue(scene);
            named[hash] = prefab;
        }

        /// <summary>Puts the Knarr on the hammer, after the Longship. The piece table is an asset that outlives the
        /// world, so this is idempotent.</summary>
        public static void AddToHammer()
        {
            if (_prefab == null || ObjectDB.instance == null)
                return;

            GameObject hammer = ObjectDB.instance.GetItemPrefab("Hammer");
            PieceTable table = hammer != null ? hammer.GetComponent<ItemDrop>()?.m_itemData?.m_shared?.m_buildPieces : null;
            if (table == null)
                return;

            table.m_pieces.RemoveAll(p => p != null && p.name == PrefabName && p != _prefab);

            if (!table.m_pieces.Contains(_prefab))
            {
                int after = table.m_pieces.FindIndex(p => p != null && p.name == DonorName);
                if (after >= 0)
                    table.m_pieces.Insert(after + 1, _prefab);
                else
                    table.m_pieces.Add(_prefab);
            }

            ApplyRecipe();
        }

        /// <summary>The hammer recipe from Knarr_Recipe. Re-run when the synced config arrives or changes: the
        /// prefab is built before a client has the server's settings.</summary>
        public static void ApplyRecipe()
        {
            if (_prefab == null || ObjectDB.instance == null)
                return;

            Piece piece = _prefab.GetComponent<Piece>();
            if (piece == null)
                return;

            string spec = NjordConfig.Knarr_Recipe != null ? NjordConfig.Knarr_Recipe.Value : "";
            NjordShipyardCosts.Cost cost = NjordShipyardCosts.Parse(spec);

            var reqs = new List<Piece.Requirement>();
            if (cost.IsValid)
            {
                foreach (var line in cost.Lines)
                {
                    GameObject item = ObjectDB.instance.GetItemPrefab(line.Prefab);
                    ItemDrop drop = item != null ? item.GetComponent<ItemDrop>() : null;
                    if (drop == null)
                        continue;

                    reqs.Add(new Piece.Requirement { m_resItem = drop, m_amount = line.Amount, m_amountPerLevel = 1, m_recover = true });
                }
            }

            if (reqs.Count == 0)
            {
                NjordDebug.Warn($"[Knarr] Knarr_Recipe \"{spec}\" names nothing this world has ({cost.Error}); the hammer keeps the last good recipe.");
                return;
            }

            piece.m_resources = reqs.ToArray();
        }

        // ─────────────────────────────────────────────────────────────
        // BUILD
        // ─────────────────────────────────────────────────────────────

        private static GameObject Build(ZNetScene scene)
        {
            GameObject trader = scene.GetPrefab(PrefabName);
            GameObject donor = scene.GetPrefab(DonorName);

            if (trader == null || donor == null)
            {
                NjordDebug.Warn($"[Knarr] {(trader == null ? PrefabName : DonorName)} is not in this world's prefab list; the Knarr cannot be built.");
                return null;
            }

            if (trader.GetComponent<NjordKnarrMark>() != null)
                return trader;   // already ours (a second ZNetScene in the same process)

            _holder = new GameObject("Njord_KnarrHolder");
            _holder.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(_holder);

            GameObject knarr = UnityEngine.Object.Instantiate(donor, _holder.transform, false);
            knarr.name = PrefabName;
            knarr.AddComponent<NjordKnarrMark>();
            knarr.AddComponent<NjordKnarrNet>();

            Transform deckFrom = trader.transform.Find("ship/visual/Customize");
            Transform visual = knarr.transform.Find("ship/visual");
            if (deckFrom == null || visual == null)
            {
                NjordDebug.Warn("[Knarr] The Trailership's deck (ship/visual/Customize) or the Longship's ship/visual is missing; the Knarr is not built.");
                UnityEngine.Object.Destroy(knarr);
                return null;
            }

            // The Longship carries a hidden copy of a trader deck of its own (also "ship/visual/Customize", every part
            // switched off; nothing in assembly_valheim refers to it). Two decks under one name made Find() return the
            // wrong one, so the Knarr keeps only the Trailership's.
            Transform hidden = visual.Find("Customize");
            if (hidden != null)
                UnityEngine.Object.DestroyImmediate(hidden.gameObject);

            // The merchant deck, at the pose it had on the Trailership's own root (both hulls are the same
            // Longship hull, so root space is the shared frame).
            GameObject deck = UnityEngine.Object.Instantiate(deckFrom.gameObject, visual, false);
            deck.name = "Customize";
            deck.transform.position = knarr.transform.TransformPoint(trader.transform.InverseTransformPoint(deckFrom.position));
            deck.transform.rotation = knarr.transform.rotation * (Quaternion.Inverse(trader.transform.rotation) * deckFrom.rotation);
            // NOT lossyScale: the deck sits under a parent that already carries the hull's scale (ship 0.8 x visual 2.8),
            // so Instantiate's local scale is already right. Setting the world scale here made the deck 2.24 times too
            // big (shields in the water, awnings over the sea: owner, 2026-11-21, "the ship doesnt fit").

            NarrowHull(knarr, RailInset);
            ReefOverAwnings(knarr, deck);
            FillShields(scene, deck);
            ClearDeckForCargo(knarr, deck);
            AddToLod(knarr, deck);

            Piece piece = knarr.GetComponent<Piece>();
            if (piece != null)
            {
                piece.m_name = "$" + NameToken;
                piece.m_description = "$" + DescriptionToken;
            }

            Rigidbody body = knarr.GetComponent<Rigidbody>();
            if (body != null && NjordConfig.Knarr_Mass != null)
                body.mass = NjordConfig.Knarr_Mass.Value;

            WearNTear wear = knarr.GetComponent<WearNTear>();
            if (wear != null)
                wear.m_health = Mathf.Max(wear.m_health, 1500f);

            Container hold = knarr.GetComponentInChildren<Container>(true);
            if (hold != null)
                hold.m_name = "$" + NameToken;

            NjordDebug.Log($"[Knarr] Built the Knarr: the Longship hull, sail and helm carrying the Trailership's merchant deck " +
                           $"({deck.GetComponentsInChildren<Renderer>(true).Length} renderers).");
            return knarr;
        }

        /// <summary>
        /// How far each rail comes in from the Longship's (owner, 2026-11-21: "the boat needs to be 0.025 thinner ... the
        /// shield frames get very slightly buried into the hull"). The Trailership hangs its shields right on a
        /// Longship's rail line; pulling the hull in by this much puts them on the outside of the planking.
        /// </summary>
        public const float RailInset = 0.025f;

        /// <summary>The hull's half-beam before and after <see cref="NarrowHull"/>, for the log and the autotest.</summary>
        public static float HalfBeamBefore { get; private set; }
        public static float HalfBeamAfter { get; private set; }

        /// <summary>
        /// Brings each rail in by <paramref name="inset"/> metres: every wear state of the hull, the water mask, the hull
        /// colliders, the float box (buoyancy reads its SIZE, Ship.cs:334) and the ladders, scaled across the beam only.
        /// The mast, sail and deck are not touched.
        /// </summary>
        private static void NarrowHull(GameObject knarr, float inset)
        {
            Transform root = knarr.transform;
            float half = HalfWidth(root, root.Find("ship/visual/hull_new/hull"));
            HalfBeamBefore = half;
            HalfBeamAfter = half;
            if (half <= inset + 0.1f)
            {
                NjordDebug.Warn($"[Knarr] Could not measure the hull's beam ({half:0.000} m); it keeps the Longship's.");
                return;
            }

            float w = (half - inset) / half;
            foreach (string path in new[] { "ship/visual/hull_new", "ship/visual/hull_worn", "ship/visual/hull_broken", "ship/visual/watermask",
                                            "ship/colliders/front_collider", "ship/colliders/head_collider", "ship/colliders/hullcullider",
                                            "ship/colliders/aft_collider", "ship/colliders/left_side", "ship/colliders/left_side (1)" })
            {
                Transform t = root.Find(path);
                if (t != null)
                    ScaleAcrossBeam(root, t, w);
            }

            foreach (string path in new[] { "interactive/ladder_left", "interactive/ladder_right" })
            {
                Transform t = root.Find(path);
                if (t != null) MoveAcrossBeam(root, t, w);
            }

            Ship ship = knarr.GetComponent<Ship>();
            if (ship != null && ship.m_floatCollider != null)
            {
                Vector3 size = ship.m_floatCollider.size;
                ship.m_floatCollider.size = new Vector3(size.x * w, size.y, size.z);
            }

            HalfBeamAfter = HalfWidth(root, root.Find("ship/visual/hull_new/hull"));
            NjordDebug.Log($"[Knarr] Hull brought in {inset * 1000f:0} mm a side: beam {HalfBeamBefore * 2f:0.000} m -> {HalfBeamAfter * 2f:0.000} m.");
        }

        /// <summary>How far above the awnings the sail's foot must stay.</summary>
        public const float AwningClearance = 0.3f;

        /// <summary>The awnings' top and the sail's lowest point at full sail, before and after the reef (root space, m).</summary>
        public static float AwningTop { get; private set; }
        public static float SailFootBefore { get; private set; }
        public static float SailFootAfter { get; private set; }

        /// <summary>
        /// The Longship's sail drops to 1.5 m above the keel line; the Trailership's awnings stand round the mast up to
        /// 3.0 m. With the mast swung toward the wind (it turns some 75 degrees either way) the sail cut straight through
        /// them (owner, 2026-11-21: "make sure sail doesnt hit tent"; seen in the autotest's T pictures).
        ///
        /// So the Knarr's sail is reefed: the point it unfurls down to (Ship.m_sailUnfurledPosition) is raised until its
        /// foot, corners included, clears the awnings by <see cref="AwningClearance"/> at full sail, whatever the mast's
        /// angle. The half-sail point is put back halfway. Njord drives the hull with its own force model, so the shorter
        /// sail costs no speed.
        /// </summary>
        private static void ReefOverAwnings(GameObject knarr, GameObject deck)
        {
            Ship ship = knarr.GetComponent<Ship>();
            Transform root = knarr.transform;
            if (ship == null || ship.m_sailUnfurledPosition == null || ship.m_sailFurledPosition == null || ship.m_sailBottomTransform == null)
            {
                NjordDebug.Warn("[Knarr] The sail has no furl points; it is not reefed.");
                return;
            }

            AwningTop = Awnings(root, deck).Select(b => b.max.y).DefaultIfEmpty(0f).Max();

            // The foot hangs below the sail-bottom bone by the corners' drop (the sheets' attach points).
            float corner = FootBelowBottom(ship, root);
            float footNow = root.InverseTransformPoint(ship.m_sailUnfurledPosition.position).y - corner;
            SailFootBefore = footNow;
            float target = AwningTop + AwningClearance;
            if (footNow >= target)
            {
                SailFootAfter = footNow;
                return;
            }

            Transform unfurled = ship.m_sailUnfurledPosition;
            Transform furled = ship.m_sailFurledPosition;
            Vector3 u = root.InverseTransformPoint(unfurled.position);
            u.y += target - footNow;
            unfurled.position = root.TransformPoint(u);

            if (ship.m_sailMidfurledPosition != null)
            {
                Vector3 f = root.InverseTransformPoint(furled.position);
                Vector3 m = root.InverseTransformPoint(ship.m_sailMidfurledPosition.position);
                m.y = Mathf.Lerp(f.y, u.y, 0.5f);
                ship.m_sailMidfurledPosition.position = root.TransformPoint(m);
            }

            SailFootAfter = target;
            NjordDebug.Log($"[Knarr] Sail reefed over the awnings: foot {footNow:0.00} m -> {target:0.00} m (awnings top out at {AwningTop:0.00} m).");
        }

        /// <summary>Root-space boxes of the awnings, their poles and the ridge beam (switched-on parts only).</summary>
        public static List<Bounds> Awnings(Transform root, GameObject deck)
        {
            var boxes = new List<Bounds>();
            foreach (MeshFilter mf in deck.GetComponentsInChildren<MeshFilter>(true))
            {
                Transform top = mf.transform.parent != null && mf.transform.parent != deck.transform ? mf.transform.parent : mf.transform;
                if (!top.gameObject.activeSelf || !mf.gameObject.activeSelf || mf.sharedMesh == null) continue;
                if (!top.name.StartsWith("ShipTen", StringComparison.Ordinal)) continue;
                var b = new Bounds(root.InverseTransformPoint(mf.transform.TransformPoint(mf.sharedMesh.bounds.center)), Vector3.zero);
                foreach (Vector3 c in Corners(mf.sharedMesh.bounds))
                    b.Encapsulate(root.InverseTransformPoint(mf.transform.TransformPoint(c)));
                boxes.Add(b);
            }
            return boxes;
        }

        /// <summary>How far below the sail-bottom bone the sail's lowest corner hangs (root space, m; 0.15 m added for
        /// the cloth's sag between the corners).</summary>
        public static float FootBelowBottom(Ship ship, Transform root)
        {
            Transform bottom = ship.m_sailBottomTransform;
            float by = root.InverseTransformPoint(bottom.position).y;
            float low = by;
            foreach (Transform t in ship.m_mastObject.GetComponentsInChildren<Transform>(true))
                if (t.name == "left_bottom" || t.name == "right_bottom")
                    low = Mathf.Min(low, root.InverseTransformPoint(t.position).y);
            return (by - low) + 0.15f;
        }

        /// <summary>The sail's lowest point as it hangs now (root space): the bone, the corners, and the sag allowance.</summary>
        public static float SailFoot(Ship ship)
        {
            Transform root = ship.transform;
            return root.InverseTransformPoint(ship.m_sailBottomTransform.position).y - FootBelowBottom(ship, root);
        }

        /// <summary>
        /// The Trailership's shields use "shieldwood_trailership": the same textures as the Drakkar's "shieldwood" but an
        /// alpha cutoff of 0.5 (the Drakkar's is 0), which cuts the wooden board out and leaves only the iron rim (read from
        /// the 1.0.21 bundle, 2026-11-21). The Knarr hangs the Drakkar's finished shield material instead; if the Drakkar
        /// is not in the world, a copy of the Trailership's own with the cutoff cleared.
        /// </summary>
        private static void FillShields(ZNetScene scene, GameObject deck)
        {
            Material filled = null;
            GameObject drakkar = scene.GetPrefab("VikingShip_Ashlands");
            if (drakkar != null)
                filled = drakkar.GetComponentsInChildren<MeshRenderer>(true)
                    .SelectMany(r => r.sharedMaterials)
                    .FirstOrDefault(m => m != null && m.name == "shieldwood");

            Transform storage = deck.transform.Find("storage");
            if (storage == null)
                return;

            int n = 0;
            foreach (MeshRenderer r in storage.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!r.name.StartsWith("Shield", StringComparison.Ordinal))
                    continue;

                Material use = filled;
                if (use == null && r.sharedMaterial != null)
                {
                    use = new Material(r.sharedMaterial) { name = "shieldwood_knarr" };
                    use.SetFloat("_Cutoff", 0f);
                    use.SetFloat("_Glossiness", 0.2f);
                    filled = use;
                }
                if (use == null)
                    continue;

                r.sharedMaterial = use;
                n++;
            }
            NjordDebug.Log($"[Knarr] Filled {n} shields with {(filled != null ? filled.name : "nothing")}.");
        }

        /// <summary>Scale a transform across the ship's beam (root x): the local axis lying across the ship is scaled and
        /// its position moves with it. The ship's transforms are all axis-aligned quarter turns.</summary>
        public static void ScaleAcrossBeam(Transform root, Transform t, float w)
        {
            Quaternion rel = Quaternion.Inverse(root.rotation) * t.rotation;
            float ax = Mathf.Abs((rel * Vector3.right).x), ay = Mathf.Abs((rel * Vector3.up).x), az = Mathf.Abs((rel * Vector3.forward).x);
            Vector3 sc = t.localScale;
            if (ax >= ay && ax >= az) sc.x *= w;
            else if (ay >= az) sc.y *= w;
            else sc.z *= w;
            t.localScale = sc;
            MoveAcrossBeam(root, t, w);
        }

        public static void MoveAcrossBeam(Transform root, Transform t, float w)
        {
            Vector3 p = root.InverseTransformPoint(t.position);
            p.x *= w;
            t.position = root.TransformPoint(p);
        }

        // Measuring helpers, used by the autotest's fit check (cargo inside the rails, shields on them). The Trailership's
        // deck fits the Longship hull as vanilla laid it out: hull +-2.76 m, shields 1.8-2.74 m out, cargo within +-2.5 m,
        // awnings +-3.1 m (read from the 1.0.21 bundle, 2026-11-21).

        /// <summary>Half the width, in the root's x, of a transform's mesh (from its bounds' corners).</summary>
        public static float HalfWidth(Transform root, Transform t)
        {
            Mesh mesh = t != null ? t.GetComponent<MeshFilter>()?.sharedMesh : null;
            if (mesh == null) return 0f;
            float max = 0f;
            foreach (Vector3 corner in Corners(mesh.bounds))
                max = Mathf.Max(max, Mathf.Abs(root.InverseTransformPoint(t.TransformPoint(corner)).x));
            return max;
        }

        /// <summary>How far from the centre line, in the root's x, a mesh's nearest point is.</summary>
        public static float InnerEdge(Transform root, Transform t)
        {
            Mesh mesh = t.GetComponent<MeshFilter>()?.sharedMesh;
            if (mesh == null) return 0f;
            float min = float.MaxValue;
            foreach (Vector3 corner in Corners(mesh.bounds))
                min = Mathf.Min(min, Mathf.Abs(root.InverseTransformPoint(t.TransformPoint(corner)).x));
            return min;
        }

        public static IEnumerable<Vector3> Corners(Bounds b)
        {
            for (int i = 0; i < 8; i++)
                yield return new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
        }

        /// <summary>
        /// The Trailership's crates and barrels stand where the Longship has its benches. A bench buried in a crate
        /// is a seat nobody can reach, so any sit box whose seat is inside the cargo's footprint goes.
        /// </summary>
        private static void ClearDeckForCargo(GameObject knarr, GameObject deck)
        {
            Transform storage = deck.transform.Find("storage");
            if (storage == null)
                return;

            var cargo = new List<Bounds>();
            foreach (Collider c in storage.GetComponentsInChildren<Collider>(true))
            {
                // Bounds of a collider on an inactive object are empty; use the box in world space instead.
                if (c is BoxCollider box)
                {
                    Vector3 centre = box.transform.TransformPoint(box.center);
                    Vector3 size = Vector3.Scale(box.size, box.transform.lossyScale);
                    cargo.Add(new Bounds(centre, new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z)) + Vector3.one * 0.3f));
                }
            }

            foreach (Chair chair in knarr.GetComponentsInChildren<Chair>(true).ToList())
            {
                Vector3 seat = chair.m_attachPoint != null ? chair.m_attachPoint.position : chair.transform.position;
                if (cargo.Any(b => b.Contains(seat)))
                {
                    NjordDebug.Log($"[Knarr] Removed the bench '{chair.name}': it sits inside the cargo.");
                    UnityEngine.Object.DestroyImmediate(chair.gameObject);
                }
            }
        }

        /// <summary>The deck's renderers join LOD 0, so they fade out with the hull instead of hanging in the air
        /// once the hull has culled.</summary>
        private static void AddToLod(GameObject knarr, GameObject deck)
        {
            LODGroup group = knarr.GetComponent<LODGroup>();
            if (group == null)
                return;

            LOD[] lods = group.GetLODs();
            if (lods.Length == 0)
                return;

            var renderers = new List<Renderer>(lods[0].renderers.Where(r => r != null));
            renderers.AddRange(deck.GetComponentsInChildren<Renderer>(true).Where(r => !(r is ParticleSystemRenderer)));
            lods[0].renderers = renderers.ToArray();
            group.SetLODs(lods);
        }

        // ─────────────────────────────────────────────────────────────
        // PER INSTANCE
        // ─────────────────────────────────────────────────────────────

        /// <summary>Container.Awake prefix: the hold's size from the synced config, before Awake builds the
        /// inventory. Per instance rather than on the prefab, because a client builds the prefab before the server's
        /// settings arrive, and a hold whose size differed between two machines would lose the overhang.</summary>
        public static void SizeHold(Container container)
        {
            if (!Enabled || container == null || !IsKnarr(container))
                return;

            int w = NjordConfig.Knarr_HoldWidth != null ? NjordConfig.Knarr_HoldWidth.Value : 8;
            int h = NjordConfig.Knarr_HoldHeight != null ? NjordConfig.Knarr_HoldHeight.Value : 5;
            container.m_width = Mathf.Clamp(w, 1, 8);
            container.m_height = Mathf.Clamp(h, 1, 8);
        }

        // ─────────────────────────────────────────────────────────────
        // CARGO WEIGHT
        // ─────────────────────────────────────────────────────────────

        private static readonly Dictionary<Ship, (float at, float kg)> _weights = new Dictionary<Ship, (float, float)>();

        /// <summary>Total weight in the Knarr's hold, re-read at most once a second.</summary>
        public static float HoldWeight(Ship ship)
        {
            if (ship == null)
                return 0f;

            if (_weights.TryGetValue(ship, out var cached) && Time.time - cached.at < 1f)
                return cached.kg;

            float kg = 0f;
            Container hold = ship.GetComponentInChildren<Container>();
            Inventory inv = hold != null ? hold.GetInventory() : null;
            if (inv != null)
                kg = inv.GetTotalWeight();

            if (_weights.Count > 64)
                _weights.Clear();
            _weights[ship] = (Time.time, kg);
            return kg;
        }

        /// <summary>
        /// The share of her top speed a loaded Knarr keeps: 1 up to Knarr_CargoLightKg, falling in a straight line
        /// to Knarr_CargoHeavySpeed at Knarr_CargoHeavyKg, and no lower past it.
        /// </summary>
        public static float CargoSpeedFactor(Ship ship)
        {
            if (!IsKnarr(ship))
                return 1f;

            float light = NjordConfig.Knarr_CargoLightKg != null ? NjordConfig.Knarr_CargoLightKg.Value : 300f;
            float heavy = NjordConfig.Knarr_CargoHeavyKg != null ? NjordConfig.Knarr_CargoHeavyKg.Value : 1500f;
            float floor = NjordConfig.Knarr_CargoHeavySpeed != null ? NjordConfig.Knarr_CargoHeavySpeed.Value : 0.7f;

            return CargoFactor(HoldWeight(ship), light, heavy, floor);
        }

        public static float CargoFactor(float kg, float light, float heavy, float floor)
        {
            floor = Mathf.Clamp01(floor);
            if (heavy <= light)
                return kg > light ? floor : 1f;

            float t = Mathf.Clamp01((kg - light) / (heavy - light));
            return Mathf.Lerp(1f, floor, t);
        }

        // ─────────────────────────────────────────────────────────────
        // WORDS
        // ─────────────────────────────────────────────────────────────

        private static readonly AccessTools.FieldRef<Localization, Dictionary<string, string>> Translations =
            AccessTools.FieldRefAccess<Localization, Dictionary<string, string>>("m_translations");

        /// <summary>From a Localization.SetupLanguage postfix, and once at load. English only for now; a translator
        /// can override every token with a Localization CSV.</summary>
        public static void AddWords(Localization loc)
        {
            if (loc == null)
                return;

            try
            {
                var words = Translations(loc);
                string name = NjordConfig.Knarr_Name != null && !string.IsNullOrWhiteSpace(NjordConfig.Knarr_Name.Value)
                    ? NjordConfig.Knarr_Name.Value.Trim()
                    : "Knarr";

                words[NameToken] = name;
                words[DescriptionToken] = "A broad-beamed merchant ship: slower than a longship, with a hold twice the size. " +
                                          "Her builder can sell from the hold while she is moored, and trade goods carried far in her hold fetch a better price.";

                foreach (var pair in NjordTrade.Words())
                    words[pair.Key] = pair.Value;

                // Localize keeps an LRU cache of what it has already translated: without a flush a renamed Knarr
                // (a config edit, or the server's synced name arriving after the client set up its language) keeps
                // the old name.
                object cache = AccessTools.Field(typeof(Localization), "m_cache")?.GetValue(loc);
                cache?.GetType().GetMethod("EvictAll")?.Invoke(cache, null);
            }
            catch (Exception e)
            {
                NjordDebug.Warn($"[Knarr] Could not add the Knarr's words: {e.Message}");
            }
        }
    }
}
