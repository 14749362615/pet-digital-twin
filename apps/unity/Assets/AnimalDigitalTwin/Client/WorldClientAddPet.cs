using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using static AnimalTwin.ObservationArt;

namespace AnimalTwin
{
    public sealed partial class WorldClient
    {
        bool showPetForm, choosingPhotos, uploadingPhotos, photoFormDone;
        string formName = "", formSpecies = "cat", formRequest, formMessage, uploadStep;
        PetInfo formPet;
        string[] formFiles = Array.Empty<string>();
        Vector2 photoScroll;
        bool focusPetName;
        IMECompositionMode? previousNameIme;

        void EnablePetNameIme(bool active)
        {
            if (active && !previousNameIme.HasValue)
            {
                previousNameIme = Input.imeCompositionMode;
                Input.imeCompositionMode = IMECompositionMode.On;
            }
            else if (!active && previousNameIme.HasValue)
            {
                Input.imeCompositionMode = previousNameIme.Value;
                previousNameIme = null;
            }
        }

        internal void ResetPetPhotoForm()
        {
            EnablePetNameIme(false);
            showPetForm = choosingPhotos = uploadingPhotos = photoFormDone = focusPetName = false;
            formPet = null; formName = ""; formSpecies = "cat"; formMessage = uploadStep = null;
            formFiles = Array.Empty<string>(); formRequest = null; photoScroll = Vector2.zero;
        }

        internal void OpenAddPetDialog(PetInfo target = null)
        {
            ResetPetPhotoForm();
            formPet = target; formName = target?.name ?? ""; formSpecies = target?.species ?? "cat";
            showMore = false; showPetForm = true; status = null;
            focusPetName = target == null;
            formRequest = Guid.NewGuid().ToString("N");
        }

        static string[] CheckPhotoFiles(string[] paths)
        {
            if (paths == null || paths.Length == 0) throw ClientErrors.ForUser(new ArgumentException("请选择至少一张照片。"));
            var unique = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in paths)
            {
                string full;
                try { full = Path.GetFullPath(path); }
                catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is IOException)
                { throw ClientErrors.ForUser(new InvalidDataException("照片路径无效，请重新选择。")); }
                if (!seen.Add(full)) continue;
                string ext = Path.GetExtension(full).ToLowerInvariant(), label = Path.GetFileName(full);
                if (ext != ".jpg" && ext != ".jpeg" && ext != ".png" && ext != ".webp")
                    throw ClientErrors.ForUser(new InvalidDataException("「" + label + "」的格式不支持。请选择 JPG、PNG 或 WebP 照片。"));
                try
                {
                    var file = new FileInfo(full);
                    if (!file.Exists || file.Length < 1 || file.Length > 12L * 1024 * 1024)
                        throw ClientErrors.ForUser(new InvalidDataException("请检查「" + label + "」是否存在，且大小为 1 字节至 12 MB。"));
                }
                catch (UnauthorizedAccessException)
                { throw ClientErrors.ForUser(new IOException("无法读取「" + label + "」。请重新选择可访问的文件。")); }
                unique.Add(full);
            }
            if (unique.Count > 12) throw ClientErrors.ForUser(new ArgumentException("每只宠物最多可保存 12 张照片。"));
            return unique.ToArray();
        }

        async void PickPhotos()
        {
            if (choosingPhotos || uploadingPhotos) return;
            choosingPhotos = true;
            var account = api;
            try
            {
                var files = await WindowsPetPhotoPicker.Choose();
                if (!this || account != api || !showPetForm || files.Length == 0) return;
                var next = CheckPhotoFiles(files);
                if (!formFiles.SequenceEqual(next, StringComparer.OrdinalIgnoreCase)) formRequest = Guid.NewGuid().ToString("N");
                formFiles = next; formMessage = null;
            }
            catch (Exception e)
            {
                if (this && account == api) formMessage = ClientErrors.ForDisplay(e, "未能读取所选照片，请重新选择。");
            }
            finally { if (this && account == api) choosingPhotos = false; }
        }

        void RememberPet(PetInfo pet)
        {
            int existing = Array.FindIndex(pets, p => p.id == pet.id);
            if (existing >= 0) pets[existing] = pet;
            else { Array.Resize(ref pets, pets.Length + 1); pets[pets.Length - 1] = pet; }
            selected = pet.id; formPet = pet;
        }

        internal async Task SubmitPetPhotos(string name, string species, string[] paths, string requestId, PetInfo target = null)
        {
            if (!signedIn || api == null || uploadingPhotos)
                throw ClientErrors.ForUser(new InvalidOperationException("请先登录，并等待当前上传完成。"));
            string trimmed = name?.Trim();
            if (target == null && (string.IsNullOrEmpty(trimmed) || trimmed.Length > 80 ||
                (species != "cat" && species != "dog")))
                throw ClientErrors.ForUser(new ArgumentException("请填写 1 至 80 个字符的名字，并选择猫或狗。"));
            var files = CheckPhotoFiles(paths);
            var account = api;
            formMessage = null; photoFormDone = false; uploadingPhotos = true;
            bool created = target == null;
            try
            {
                for (int i = 0; i < files.Length; i++)
                {
                    uploadStep = "正在上传照片 " + (i + 1) + " / " + files.Length;
                    // Once the first upload commits the profile, retry the remaining files against that same ID.
                    formFiles = files.Skip(i).ToArray();
                    if (target == null)
                        target = await account.CreatePetFromPhoto(trimmed, species, files[i], requestId);
                    else await account.UploadPetPhoto(target.id, files[i]);
                    if (!this || account != api) throw new OperationCanceledException();
                    RememberPet(target);
                    if (portraits) portraits.Invalidate(target.id);
                }
                formFiles = Array.Empty<string>();
                if (!created || files.Length > 1)
                {
                    try
                    {
                        var fresh = await account.GetPet(target.id);
                        if (!this || account != api) throw new OperationCanceledException();
                        RememberPet(fresh);
                    }
                    catch (Exception e) when (!(e is OperationCanceledException) && this && account == api)
                    {
                        target.habitat_status = "refresh_needed";
                        formMessage = "照片已上传，档案状态暂时无法刷新。可稍后在「更多」中刷新。";
                    }
                }
                if (!this || account != api) throw new OperationCanceledException();
                photoFormDone = true; photoScroll = Vector2.zero;
                if (string.IsNullOrEmpty(formMessage)) formMessage = files.Length == 1 ? "照片已保存到账户。" : files.Length + " 张照片已保存到账户。";
            }
            finally { if (this && account == api) { uploadingPhotos = false; uploadStep = null; } }
        }

        async void ConfirmPetPhotos()
        {
            bool newPet = formPet == null;
            int total = formFiles.Length;
            try { await SubmitPetPhotos(formName, formSpecies, formFiles, formRequest, formPet); }
            catch (Exception e)
            {
                if (!this || !showPetForm) return;
                formMessage = ClientErrors.ForDisplay(e, "上传未完成，所选照片已保留，可以重试。");
                if (formPet != null && (newPet || formFiles.Length < total))
                    formMessage = "「" + formPet.DisplayName + "」的档案已保留，还有 " + formFiles.Length + " 张待上传。" + formMessage;
            }
        }

        void DrawPetPhotoForm()
        {
            bool working = choosingPhotos || uploadingPhotos;
            bool composing = previousNameIme.HasValue && !string.IsNullOrEmpty(Input.compositionString);
            if ((working || formPet != null) && previousNameIme.HasValue) EnablePetNameIme(false);
            if (!working && !composing && Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape)
            {
                // Some Windows IMEs clear their composition before Unity receives Escape.
                if (previousNameIme.HasValue) { GUIUtility.keyboardControl = 0; EnablePetNameIme(false); }
                else ResetPetPhotoForm();
                Event.current.Use();
                if (!showPetForm) return;
            }
            float w = Mathf.Min(468, Screen.width - 24), h = Mathf.Min(photoFormDone ? 382 : 510, Screen.height - 24);
            var r = new Rect((Screen.width - w) * .5f, (Screen.height - h) * .5f, w, h);
            Box(new Rect(0, 0, Screen.width, Screen.height), new Color(.07f, .11f, .07f, .35f));
            Surface(r, Paper, Line, 12);
            string title = photoFormDone ? "照片已保存" : formPet == null ? "添加宠物" : "补充照片";
            GUI.Label(new Rect(r.x + 22, r.y + 12, w - 110, 36), title, titleText);
            GUI.enabled = !working;
            if (ActionButton(new Rect(r.xMax - 85, r.y + 13, 65, 31), "关闭", false, Mark.Close))
            { ResetPetPhotoForm(); GUIUtility.ExitGUI(); }
            GUI.enabled = true;
            GUILayout.BeginArea(new Rect(r.x + 22, r.y + 59, w - 44, h - 72));
            photoScroll = GUILayout.BeginScrollView(photoScroll, false, false);
            if (photoFormDone) DrawPhotoReceipt();
            else
            {
                GUI.enabled = !working;
                if (formPet == null)
                {
                    GUILayout.Label("宠物名字", secondaryText, GUILayout.Height(21));
                    GUI.SetNextControlName("PetPhotoName");
                    string name = GUILayout.TextField(formName, 80, editField, GUILayout.Height(35));
                    if (focusPetName && Event.current.type == EventType.Repaint)
                    { GUI.FocusControl("PetPhotoName"); focusPetName = false; }
                    EnablePetNameIme(!working && GUI.GetNameOfFocusedControl() == "PetPhotoName");
                    if (name.Trim() != formName.Trim()) formRequest = Guid.NewGuid().ToString("N");
                    formName = name;
                    GUILayout.Space(9); GUILayout.Label("宠物种类", secondaryText, GUILayout.Height(21));
                    var row = GUILayoutUtility.GetRect(40, 34, GUILayout.ExpandWidth(true));
                    float half = (row.width - 8) / 2;
                    if (ActionButton(new Rect(row.x, row.y, half, row.height), "猫", formSpecies == "cat") && formSpecies != "cat")
                    { formSpecies = "cat"; formRequest = Guid.NewGuid().ToString("N"); }
                    if (ActionButton(new Rect(row.x + half + 8, row.y, half, row.height), "狗", formSpecies == "dog") && formSpecies != "dog")
                    { formSpecies = "dog"; formRequest = Guid.NewGuid().ToString("N"); }
                }
                else GUILayout.Label(formPet.DisplayName, sectionText, GUILayout.Height(29));
                Heading("宠物照片");
                Read(formPet == null ? "首张照片将作为头像，可同时选择不同角度的照片。" : "选择这只宠物的其他照片，可补充侧面、背面或花纹细节。");
                GUILayout.Space(5);
                if (RowButton(choosingPhotos ? "正在选择…" : formFiles.Length == 0 ? "选择照片…" : "重新选择照片…")) PickPhotos();
                if (formFiles.Length == 0) Read("支持 JPG、PNG、WebP。每张不超过 12 MB，每只最多 12 张。");
                else foreach (var path in formFiles) Read(Path.GetFileName(path));
                GUILayout.Space(9);
                if (!string.IsNullOrEmpty(formMessage)) { Read(formMessage); GUILayout.Space(5); }
                GUI.enabled = !working && !composing && formFiles.Length > 0 && (formPet != null || !string.IsNullOrWhiteSpace(formName));
                if (RowButton(uploadingPhotos ? uploadStep : formPet == null ? "创建档案并上传" : "上传照片", true)) ConfirmPetPhotos();
                GUI.enabled = true;
            }
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        void DrawPhotoReceipt()
        {
            var pet = formPet;
            var header = GUILayoutUtility.GetRect(60, 72, GUILayout.ExpandWidth(true));
            residents.TryGetValue(pet.id, out var actor);
            DrawPortrait(new Rect(header.x, header.y + 3, 62, 62), pet, actor);
            GUI.Label(new Rect(header.x + 76, header.y + 2, header.width - 76, 34), pet.DisplayName, sectionText);
            GUI.Label(new Rect(header.x + 76, header.y + 35, header.width - 76, 26), ActivityOf(pet, actor), secondaryText);
            Read(formMessage);
            if (pet.habitat_status == "needs_standing_clip")
            {
                Read("在工作室确认形象并发布站姿动作后，即可入住栖息地。");
                if (RowButton("打开建模工作室", true)) OpenModelingStudio(pet.id);
            }
            GUILayout.Space(5);
            if (RowButton("继续补充照片")) { OpenAddPetDialog(pet); GUIUtility.ExitGUI(); }
            if (RowButton("返回栖息地", pet.habitat_status != "needs_standing_clip"))
            { ResetPetPhotoForm(); GUIUtility.ExitGUI(); }
        }
    }
}
