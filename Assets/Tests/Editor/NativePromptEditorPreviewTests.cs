using NativePrompt.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace NativePrompt.Tests
{
    public sealed class NativePromptEditorPreviewTests
    {
        private EditorNativePromptPresenter _presenter;

        [SetUp]
        public void SetUp()
        {
            _presenter = new EditorNativePromptPresenter();
        }

        [TearDown]
        public void TearDown()
        {
            _presenter.Reset();
        }

        [Test]
        public void PreviewAssets_AreLoadableOutsidePlayerSpecialFolders()
        {
            Assert.That(EditorNativePromptPresenter.PreviewAssetsAreLoadable(), Is.True);
            Assert.That(EditorNativePromptPresenter.PreviewAssetsRoot, Does.Not.Contain("/Resources"));
            Assert.That(EditorNativePromptPresenter.PreviewAssetsRoot, Does.Not.Contain("/StreamingAssets"));
        }

        [Test]
        public void PreviewPanel_ClearsDepthStencilWithoutClearingSceneColor()
        {
            const string path = EditorNativePromptPresenter.PreviewAssetsRoot +
                "/NativePromptPreviewPanelSettings.asset";
            var settings = AssetDatabase.LoadAssetAtPath<PanelSettings>(path);

            Assert.That(settings, Is.Not.Null);
            Assert.That(settings.clearDepthStencil, Is.True);
            Assert.That(settings.clearColor, Is.False);
        }

        [Test]
        public void Alert_UsesIosCardStructure()
        {
            _presenter.ShowAlert(
                "alert",
                new AlertOptions
                {
                    Title = "Title",
                    Content = "Message",
                    NoButtonText = "No",
                    YesButtonText = "Yes"
                },
                (_, _) => { });

            VisualElement root = _presenter.RootForTesting;
            Assert.That(root.Q<VisualElement>(className: "np-alert-card"), Is.Not.Null);
            Assert.That(root.Query<Button>(className: "np-alert-action").ToList(), Has.Count.EqualTo(2));

            _presenter.DismissAlert("alert");
            Assert.That(root.Q<VisualElement>(className: "np-alert-card"), Is.Null);
        }

        [Test]
        public void Alert_DisplaysJoinedArabicAndMixedHebrew()
        {
            _presenter.ShowAlert(
                "rtl",
                new AlertOptions
                {
                    Title = "שלום (Unity 1.7)!",
                    Content = "سلام",
                    YesButtonText = "Unity: שלום!",
                    NoButtonText = "Cancel"
                },
                (_, _) => { });

            VisualElement root = _presenter.RootForTesting;
            Assert.That(root.Q<Label>(className: "np-alert-title").text,
                Is.EqualTo("!(Unity 1.7) \u05dd\u05d5\u05dc\u05e9"));
            Assert.That(root.Q<Label>(className: "np-alert-content").text,
                Is.EqualTo("\ufee1\ufefc\ufeb3"));
            var buttons = root.Query<Button>(className: "np-alert-action").ToList();
            Assert.That(buttons[0].text, Is.EqualTo("Cancel"));
            Assert.That(buttons[1].text, Is.EqualTo("Unity: \u05dd\u05d5\u05dc\u05e9!"));
        }

        [Test]
        public void ArabicVowelMarks_StayWithTheirJoinedLetters()
        {
            Assert.That(EditorPreviewBidirectionalText.ToVisualOrder("سَلَامٌ"),
                Is.EqualTo("\ufee1\u064c\ufefc\u064e\ufeb3\u064e"));
        }

        [Test]
        public void RtlText_WrapsInLogicalReadingOrderAndKeepsExplicitParagraphs()
        {
            string rendered = EditorPreviewBidirectionalText.ToVisualOrder(
                "שלום עולם\r\nUnity", line => line.Length <= 4);

            Assert.That(rendered, Is.EqualTo(
                "\u05dd\u05d5\u05dc\u05e9\n\u05dd\u05dc\u05d5\u05e2\nUnity"));
        }

        [Test]
        public void ContentOnlyAlert_CentersContentInBodyArea()
        {
            _presenter.ShowAlert(
                "alert",
                new AlertOptions
                {
                    Content = "Content only alert",
                    CloseButtonText = "Close"
                },
                (_, _) => { });

            VisualElement root = _presenter.RootForTesting;
            Assert.That(root.Q<Label>(className: "np-alert-content--only"), Is.Not.Null);
            Assert.That(root.Query<Button>(className: "np-alert-action").ToList(), Has.Count.EqualTo(1));
        }

        [Test]
        public void BottomSheet_UsesIosActionGroupAndSeparateCancel()
        {
            _presenter.ShowBottomSheet(
                "sheet",
                new BottomSheetOptions
                {
                    Title = "Title",
                    Content = "Message",
                    CancelButtonText = "Cancel",
                    Actions = new[]
                    {
                        new BottomSheetAction { Id = "first", Text = "First" },
                        new BottomSheetAction
                        {
                            Id = "delete",
                            Text = "Delete",
                            Style = BottomSheetActionStyle.Destructive
                        }
                    }
                },
                (_, _) => { },
                _ => { });

            VisualElement root = _presenter.RootForTesting;
            Assert.That(root.Q<VisualElement>(className: "np-sheet-group"), Is.Not.Null);
            Assert.That(root.Query<Button>(className: "np-sheet-action").ToList(), Has.Count.EqualTo(2));
            Assert.That(root.Q<Button>(className: "np-sheet-cancel"), Is.Not.Null);
        }

        [Test]
        public void ToastAndLoading_ReflectPositionAndBlockingOptions()
        {
            _presenter.ShowToast(
                "toast",
                new ToastOptions
                {
                    Message = "Saved",
                    Position = ToastPosition.Top,
                    DismissOnTap = true
                },
                _ => { });
            _presenter.ShowLoading(
                "loading",
                new LoadingOptions
                {
                    BlocksInteraction = true,
                    ShowsBackground = true,
                    BackgroundColor = Color.white,
                    BackgroundOpacity = 0.5f,
                    Position = LoadingPosition.BottomRight,
                    Size = LoadingSize.Large,
                    Message = "Working"
                },
                true);

            VisualElement root = _presenter.RootForTesting;
            Assert.That(
                root.Q<VisualElement>(className: "np-toast-positioner--top"),
                Is.Not.Null);
            Assert.That(
                root.Q<VisualElement>(className: "np-loading-positioner--bottom-right"),
                Is.Not.Null);
            Assert.That(
                root.Q<VisualElement>("native-prompt-loading-layer").pickingMode,
                Is.EqualTo(PickingMode.Position));
            Assert.That(root.Q<VisualElement>(className: "np-loading-spinner"), Is.Not.Null);
            Assert.That(root.Q<Label>(className: "np-loading-message").text, Is.EqualTo("Working"));
        }

        [Test]
        public void BottomSheetToastAndLoading_UseBidirectionalText()
        {
            const string arabic = "سلام";
            const string visualArabic = "\ufee1\ufefc\ufeb3";
            _presenter.ShowBottomSheet(
                "sheet",
                new BottomSheetOptions
                {
                    CancelButtonText = arabic,
                    Actions = new[] { new BottomSheetAction { Id = "first", Text = arabic } }
                },
                (_, _) => { },
                _ => { });
            _presenter.ShowToast("toast", new ToastOptions { Message = arabic }, _ => { });
            _presenter.ShowLoading("loading", new LoadingOptions { Message = arabic }, true);

            VisualElement root = _presenter.RootForTesting;
            Assert.That(root.Q<Button>(className: "np-sheet-action").text, Is.EqualTo(visualArabic));
            Assert.That(root.Q<Button>(className: "np-sheet-cancel").text, Is.EqualTo(visualArabic));
            Assert.That(root.Q<Label>(className: "np-toast-label").text, Is.EqualTo(visualArabic));
            Assert.That(root.Q<Label>(className: "np-loading-message").text, Is.EqualTo(visualArabic));
        }

        [Test]
        public void StoreReview_UsesImageFreeIosStyleAndCanBeDismissed()
        {
            _presenter.ShowReview();

            VisualElement root = _presenter.RootForTesting;
            Assert.That(root.Q<VisualElement>(className: "np-review-card"), Is.Not.Null);
            Assert.That(root.Q<VisualElement>(className: "np-review-app-icon"), Is.Not.Null);
            Assert.That(root.Query<Image>().ToList(), Is.Empty);
            Assert.That(root.Query<Button>(className: "np-review-star").ToList(), Has.Count.EqualTo(5));
            Assert.That(root.Q<Button>("native-prompt-review-not-now").text, Is.EqualTo("Not Now"));
            Assert.That(root.Q<Button>("native-prompt-review-submit").text, Is.EqualTo("Submit"));

            _presenter.SelectReviewRating(3);
            var stars = root.Query<Button>(className: "np-review-star").ToList();
            Assert.That(stars[0].text, Is.EqualTo("★"));
            Assert.That(stars[2].text, Is.EqualTo("★"));
            Assert.That(stars[3].text, Is.EqualTo("☆"));
            Assert.That(
                root.Q<Button>("native-prompt-review-not-now").style.display.value,
                Is.EqualTo(DisplayStyle.None));
            Assert.That(
                root.Q<Button>("native-prompt-review-submit").style.display.value,
                Is.EqualTo(DisplayStyle.Flex));

            _presenter.DismissReview();
            Assert.That(root.Q<VisualElement>(className: "np-review-card"), Is.Null);
        }
    }
}
