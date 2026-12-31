using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Gfl2.Destroyer
{
    public sealed partial class DestroyerAppearance
    {
        private SignatureBook signatureBook;
        private bool signatureChecked;
        private OriginalRig signatureRig;
        private SignatureAttachment signatureAttachment;
        private string signatureDraftOwner, signatureBoundOwner;
        private SignatureBook.Look signatureDraft;
        private int signatureRevision;
        private int appliedSignatureRevision = -1;
        private bool signatureReady;

        internal SignatureBook Signatures
        {
            get
            {
                if (signatureChecked || catalog == null) return signatureBook;
                signatureChecked = true;
                try
                {
                    signatureBook = new SignatureBook(Path.Combine(catalog.Root, "SignatureCatalog", "signature-catalog.json"),
                        Path.Combine(BepInEx.Paths.ConfigPath, "local.gfl2.signature-looks.json"),
                        SignatureVisual.Available, message => Logger.LogWarning(message));
                }
                catch (Exception e) { WarnOnce("signature-book", "Signature cosmetics unavailable: " + e.Message); }
                return signatureBook;
            }
        }

        private AppearancePack.PresentationSkin signatureSkin;
        private AppearancePack.PerformanceProps performanceProps;
        private bool presentationChecked;

        private void ReleasePresentationSkin()
        {
            performanceProps?.Dispose();
            performanceProps = null;
            signatureSkin?.Dispose();
            signatureSkin = null;
            presentationChecked = false;
        }

        private void BindPresentationSkin(OriginalRig rig, int id, int layer)
        {
            if (presentationChecked || !bodyPacks.TryGetValue(id, out var pack) ||
                !bodyRenderers.TryGetValue(id, out var renderers) || renderers.Count == 0) return;
            presentationChecked = true;
            // Native props have their own verified skin. A costume with no
            // optional body-weight patch must still receive its performance.
            performanceProps = pack.OpenPerformanceProps(rig, layer, false);
            try
            {
                signatureSkin = AppearancePack.PresentationSkin.Load(pack, rig);
                if (signatureSkin == null) return;
                // Dictionary keys belong to host renderers or empty slot anchors,
                // not to the dedicated presentation renderers.
                foreach (var entry in changed.Values)
                    if (entry.SourceRig == rig && entry.Pack == pack)
                        signatureSkin.Attach(entry.Renderer, entry.Slot, entry.FaceWeights);
            }
            catch (Exception ex)
            {
                signatureSkin?.Dispose();
                signatureSkin = null;
                WarnOnce("presentation-skin:" + rig.RefitModelName + pack.PresentationVariant,
                    "Skipped presentation bindings for " + rig.RefitModelName + ": " + ex.Message);
            }
        }

        internal void PreviewSignature(string id, SignatureBook.Look look)
        {
            signatureDraftOwner = id;
            signatureDraft = look;
            ++signatureRevision;
        }

        internal bool PlaySignatureMotion(string owner, bool inspect)
        {
            if (owner != signatureDraftOwner || owner != signatureBoundOwner || !signatureReady ||
                appliedSignatureRevision != signatureRevision || signatureRig == null || !signatureRig.Alive) return false;
            if (inspect) return signatureRig.InspectSignature();
            signatureRig.ReplaySignature();
            return true;
        }

        internal void EndSignaturePreview(OriginalRig rig = null)
        {
            if (rig != null && rig != signatureRig) return;
            ReleasePresentationSkin();
            signatureAttachment?.Dispose();
            if (signatureRig != null)
            {
                signatureRig.HeldAppearance = null;
                signatureRig.EndRefitMotion();
            }
            signatureAttachment = null;
            signatureRig = null;
            signatureBoundOwner = null;
            signatureReady = false;
            appliedSignatureRevision = -1;
        }

        private void PoseRefitPortrait(OriginalRig rig, BodyOwner owner, int layer)
        {
            rig.SquadView?.BeforePortraitPose();
            var doll = wardrobe != null && wardrobe.IsEscortRefitBody(owner.Body) && !rig.WearsTarkovGear
                ? Signatures?.Find(owner.BoundCharacterId) : null;
            if (doll == null)
            {
                EndSignaturePreview(rig);
                rig.PoseSignature(false);
                PoseEquippedPortrait(rig,owner,layer);
                return;
            }
            rig.EndSquadPreview();
            try
            {
                if (signatureRig != rig)
                {
                    EndSignaturePreview();
                    signatureRig = rig;
                    signatureAttachment = new SignatureAttachment();
                }
                if (appliedSignatureRevision != signatureRevision || signatureBoundOwner != doll.id)
                {
                    rig.PoseSignature(true);
                    var look = signatureDraftOwner == doll.id && signatureDraft != null ? signatureDraft : Signatures.Read(doll);
                    bool native = bodyPacks.TryGetValue(owner.Body.GetInstanceID(), out var activePack) &&
                        activePack.OriginalLibrary?.Layer?.Active == true;
                    signatureReady = signatureAttachment.Set(rig, Signatures, look, layer, native);
                    signatureBoundOwner = doll.id;
                    appliedSignatureRevision = signatureRevision;
                }
                rig.PoseSignature(signatureReady);
                if (signatureReady)
                {
                    BindPresentationSkin(rig, owner.Body.GetInstanceID(), layer);
                    rig.SamplePerformanceProps(performanceProps);
                    signatureAttachment.Tick(rig, performanceProps?.OwnsEntranceCue == true);
                }
                else ReleasePresentationSkin();
            }
            catch (Exception e)
            {
                EndSignaturePreview();
                WarnOnce("signature-pose:" + doll.id, "Refit preview " + doll.id + ": " + e.Message);
                rig.PoseSignature(false);
            }
        }
    }

    // A reversible mask affecting only the inventory model's own preview hierarchy.
    internal sealed class SignatureAttachment : IDisposable
    {
        private GameObject prop;
        private Transform hiddenRoot;
        private readonly Dictionary<Renderer, bool> hidden = new Dictionary<Renderer, bool>();
        private float scanAt;
        private bool entrancePending;

        internal static GameObject Create(Transform root, SignatureBook book, SignatureBook.Look look, int layer,
            bool linearTarget = false, bool held = false, bool world = false, bool firstPerson=false)
        {
            var model = book.Skin(look.skin)?.model;
            if (root == null || string.IsNullOrEmpty(model) || !SignatureVisual.Available(model)) return null;
            var obj = SignatureVisual.Create(root, model, book.Models(look), linearTarget, held, world,firstPerson);
            if (obj != null)
                foreach (var t in obj.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
            return obj;
        }

        internal static GameObject Attach(OriginalRig rig, SignatureBook book, SignatureBook.Look look, int layer, bool native)
        {
            bool useLayer = native && SignatureHeldLayer.Supported;
            var obj = Create(rig.SignatureAnchor,book,look,layer,held:useLayer);
            if (obj && useLayer) rig.HeldAppearance = obj.AddComponent<SignatureHeldModel>();
            else rig.HeldAppearance = null;
            return obj;
        }

        internal bool Set(OriginalRig rig, SignatureBook book, SignatureBook.Look look, int layer, bool native)
        {
            var next = Attach(rig, book, look, layer, native);
            if (prop != null) { prop.SetActive(false); Object.Destroy(prop); }
            bool entrance = prop == null;
            prop = next;
            if (entrance && prop != null) entrancePending = true;
            if (prop == null) Restore();
            return prop != null;
        }

        internal void Tick(OriginalRig rig, bool redirected)
        {
            // Wait for the verified secondary socket. A missing optional file
            // retains the original preview's fallback on the primary item.
            if (entrancePending)
            {
                entrancePending = false;
                if (!redirected) SignatureVisual.PlayEntrance(prop, rig.RefitModelName);
            }
            // Integrated props have no external mount. In either case never overlay the vanilla preview.
            var root = rig.ResolveWeaponTransform();
            // Changing only the optic leaves the preview root intact. Rebuild the mask
            // before a detached part can be hidden on another weapon or item icon.
            bool rebuild = root != hiddenRoot || (root == null && hidden.Count != 0);
            if (!rebuild && root != null)
                foreach (var pair in hidden)
                    if (pair.Key == null || !pair.Key.transform.IsChildOf(root)) { rebuild = true; break; }
            if (rebuild) { Restore(); hiddenRoot = root; scanAt = 0; }
            if (root != null && Time.unscaledTime >= scanAt)
            {
                scanAt = Time.unscaledTime + .25f;
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                    if (r != null && !hidden.ContainsKey(r) && !r.transform.IsChildOf(rig.Holder))
                        hidden.Add(r, r.forceRenderingOff);
            }
            foreach (var pair in hidden)
                if (pair.Key != null) pair.Key.forceRenderingOff = true;
        }

        private void Restore()
        {
            foreach (var pair in hidden)
                if (pair.Key != null && pair.Key.forceRenderingOff) pair.Key.forceRenderingOff = pair.Value;
            hidden.Clear();
            hiddenRoot = null;
        }

        public void Dispose()
        {
            Restore();
            if (prop != null) { prop.SetActive(false); Object.Destroy(prop); }
            prop = null;
        }
    }
}
