using System;
using System.Linq;
using JumpSchool.Model;
using UnityEngine;

namespace JumpSchool.View.Interface
{
    /// <summary>The result of the study as the school report: the higher the tower, the more unseen levels a pupil of this kind won.</summary>
    public class ReportPage : Page
    {
        [Serializable]
        private class Report
        {
            public int levels, runs;
            public Mark[] pupils;
        }

        [Serializable]
        private class Mark
        {
            public string id;
            public float wins; // share of the unseen levels, the mean of all runs
        }

        [Tooltip("Written by the study (training/), never by hand")] [SerializeField] private TextAsset _report;
        [SerializeField] private Cast _cast;
        [SerializeField] private Tower[] _towers;
        [SerializeField] private Label _explanation, _story;
        [Tooltip("The height of a tower for a pupil that wins every level, in blocks")] [SerializeField] private float _blocksForAll = 8;

        private Mark[] _marks;

        protected override void OnBind()
        {
            var report = JsonUtility.FromJson<Report>(_report.text);
            _marks = report.pupils.OrderByDescending(mark => mark.wins).ToArray();
            _explanation.Show("report.explanation", report.levels, report.runs);
            for (int i = 0; i < _towers.Length; i++)
            {
                string id = _marks[i].id;
                _towers[i].Sign.Selected += () => _story.Show("story." + id);
            }
        }

        protected override void OnOpen()
        {
            for (int i = 0; i < _towers.Length; i++)
            {
                _towers[i].Show(_cast.Of(_marks[i].id), Words.Percent(_marks[i].wins), 0, golden: i == 0);
                _towers[i].Grow(_marks[i].wins * _blocksForAll, 0.06f * i);
            }
        }
    }
}
