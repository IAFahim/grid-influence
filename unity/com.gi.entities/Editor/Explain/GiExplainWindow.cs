using System.Collections.Generic;
using Gi.Entities.Presentation;
using Unity.Entities;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Gi.Entities.Editor
{
    public sealed class GiExplainWindow : EditorWindow
    {
        private readonly GiExplainModel _model = new GiExplainModel();
        private DropdownField _worlds;
        private PopupField<int> _layers;
        private GiWorldInfo _selectedWorld;
        private Button _explain;
        private FloatField _x;
        private FloatField _y;
        private Label _summary;
        private VisualElement _contributions;
        private VisualElement _recipe;
        private GiSourceInspector _entity;
        private IVisualElementScheduledItem _poll;
        private GiExplainResult _shown;
        private GiEntityReport _shownReport;

        public GiExplainModel Model => _model;

        [MenuItem("Gi/Explain Cell")]
        public static GiExplainWindow Open()
        {
            var window = GetWindow<GiExplainWindow>("Gi Explain");
            window.Show();
            return window;
        }

        public static void ExplainAt(string ecsWorld, int layerKey, Vector2 world)
        {
            var window = Open();
            window.Query(ecsWorld, layerKey, world);
        }

        public void CreateGUI()
        {
            var root = rootVisualElement;
            _worlds = new DropdownField("ECS world");
            _layers = new PopupField<int>
            {
                label = "Layer",
                formatSelectedValueCallback = LayerLabel,
                formatListItemCallback = LayerLabel,
            };
            _x = new FloatField("X");
            _y = new FloatField("Y");
            root.Add(_worlds);
            root.Add(_layers);
            root.Add(_x);
            root.Add(_y);
            _explain = new Button(Submit) { text = "Explain cell" };
            root.Add(_explain);
            root.Add(new Button(InspectSelected) { text = "Inspect selected entity" });
            _summary = new Label("Pick a cell in the Field window, or enter one here.");
            root.Add(_summary);
            _contributions = new VisualElement();
            root.Add(_contributions);
            root.Add(new Label("Recipe"));
            _recipe = new VisualElement();
            root.Add(_recipe);
            root.Add(new Label("Entity"));
            _entity = new GiSourceInspector();
            _entity.Show(null);
            root.Add(_entity);

            _worlds.RegisterValueChangedCallback(_ => FillLayers());
            _layers.RegisterValueChangedCallback(_ => ClearExplanation());
            GiInspectorBoard.WorldsChanged += RefreshWorlds;
            RefreshWorlds();
            _poll = root.schedule.Execute(Tick).Every(100);
        }

        public void Query(string ecsWorld, int layerKey, Vector2 world)
        {
            if (_worlds == null) CreateGUI();

            if (!_worlds.choices.Contains(ecsWorld)) RefreshWorlds();
            if (!_worlds.choices.Contains(ecsWorld)) return;

            _worlds.SetValueWithoutNotify(ecsWorld);
            FillLayers();
            if (!_layers.choices.Contains(layerKey)) return;

            _layers.SetValueWithoutNotify(layerKey);
            _x.SetValueWithoutNotify(world.x);
            _y.SetValueWithoutNotify(world.y);
            Submit();
        }

        public void Tick()
        {
            _model.Poll();
            Present();
            Selected();
        }

        private void OnDisable()
        {
            GiInspectorBoard.WorldsChanged -= RefreshWorlds;
            _poll?.Pause();
            _model.Clear();
        }

        private void RefreshWorlds()
        {
            if (_worlds == null) return;

            var names = new List<string>();
            foreach (var world in GiInspectorBoard.All)
                if (world.Alive)
                    names.Add(world.EcsWorld);
            _worlds.choices = names;
            if (!names.Contains(_worlds.value)) _worlds.SetValueWithoutNotify(names.Count == 0 ? string.Empty : names[0]);
            FillLayers();
        }

        private void FillLayers()
        {
            var info = GiInspectorBoard.Find(_worlds.value);
            var changedWorld = _selectedWorld != info;
            var sameWorld = _selectedWorld != null && info != null && _selectedWorld.EcsWorld == info.EcsWorld;
            _selectedWorld = info;

            var layers = new List<int>();
            if (info != null && info.Alive)
                for (var key = 0; key < info.LayerCount; key++)
                    layers.Add(key);
            _layers.choices = layers;
            _layers.SetValueWithoutNotify(sameWorld && layers.Contains(_layers.value) ? _layers.value : 0);
            _layers.SetEnabled(layers.Count > 0);
            _explain.SetEnabled(layers.Count > 0);
            if (changedWorld || layers.Count == 0) ClearExplanation();
        }

        private string LayerLabel(int key)
        {
            return _selectedWorld?.LayerLabel(key) ?? string.Empty;
        }

        private void ClearExplanation()
        {
            _model.Clear();
            Present();
            _summary.text = _layers.choices.Count == 0
                ? "Press Play or open a SubScene with a Gi Profile to inspect its field."
                : "Pick a cell in the Field window, or enter one here.";
        }

        private void Submit()
        {
            if (_selectedWorld == null || !_selectedWorld.Alive || !_layers.choices.Contains(_layers.value)) return;

            ClearExplanation();
            _model.Explain(_selectedWorld.EcsWorld, _layers.value, new Vector2(_x.value, _y.value));
            _summary.text = "Waiting for a simulation update";
        }

        private void InspectSelected()
        {
            if (!GiEntitySelection.TryGetSelected(out var world, out var entity)) return;

            _model.Inspect(world.Name, entity);
        }

        private void Selected()
        {
            if (_model.Waiting || !GiEntitySelection.TryGetSelected(out var world, out var entity)) return;
            if (_selectedWorld == null || _selectedWorld.EcsWorld != world.Name) return;

            _model.Inspect(world.Name, entity);
        }

        private void Present()
        {
            if (_model.Report != _shownReport)
            {
                _shownReport = _model.Report;
                _entity.Show(_shownReport);
            }

            if (_model.Latest == _shown) return;

            _shown = _model.Latest;
            _contributions.Clear();
            _recipe.Clear();
            if (_shown == null) return;

            _summary.text = _shown.Valid ? GiExplainText.Summary(_shown.Explanation) : "Nothing to explain at that cell.";
            for (var i = 0; i < _shown.Contributions.Length; i++)
            {
                var entity = _shown.Entities[i];
                var world = _selectedWorld.EcsWorld;
                var button = new Button(() => Follow(world, entity)) { text = GiExplainText.Contribution(_shown.Contributions[i]) };
                button.SetEnabled(entity != Entity.Null);
                _contributions.Add(button);
            }

            if (_shown.Steps.Length == 0) _recipe.Add(new Label("This is a deposited layer; there is no recipe."));
            foreach (var step in _shown.Steps) _recipe.Add(new Label(GiExplainText.Step(step)));
        }

        private void Follow(string ecsWorld, Entity entity)
        {
            var world = GiEntitySelection.Find(ecsWorld);
            if (GiEntitySelection.Select(world, entity)) _model.Inspect(ecsWorld, entity);
        }
    }
}
