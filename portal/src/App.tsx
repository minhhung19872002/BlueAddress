import { NavLink, Route, Routes } from 'react-router-dom'
import { Result, Button } from 'antd'
import { Link } from 'react-router-dom'
import { useConfig } from './config'
import HomePage from './pages/HomePage'
import HousePage from './pages/HousePage'
import FeedbackPage from './pages/FeedbackPage'
import TrackPage from './pages/TrackPage'

export default function App() {
  const cfg = useConfig()
  return (
    <div style={{ minHeight: '100vh', display: 'flex', flexDirection: 'column' }}>
      <header className="pt-header">
        <div className="pt-wrap" style={{ padding: '14px 16px', display: 'flex', alignItems: 'center', gap: 16, flexWrap: 'wrap', justifyContent: 'space-between' }}>
          <Link to="/" style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
            <img src="/tra-cuu/favicon.svg" alt="" width={34} height={34} />
            <div>
              <div style={{ fontWeight: 700, fontSize: 17 }}>Tra cứu số nhà – địa chỉ số</div>
              <div style={{ fontSize: 12, opacity: 0.85 }}>{cfg ? `${cfg.unitName}, ${cfg.provinceName}` : ' '}</div>
            </div>
          </Link>
          <nav className="pt-nav">
            <NavLink to="/" end>Tra cứu địa chỉ</NavLink>
            <NavLink to="/gui-phan-anh">Gửi phản ánh, đề nghị</NavLink>
            <NavLink to="/tra-cuu-ket-qua">Tra cứu kết quả</NavLink>
          </nav>
        </div>
      </header>
      <main className="pt-wrap" style={{ flex: 1, width: '100%', paddingTop: 20, paddingBottom: 32 }}>
        <Routes>
          <Route path="/" element={<HomePage />} />
          <Route path="/q/:token" element={<HousePage />} />
          <Route path="/gui-phan-anh" element={<FeedbackPage />} />
          <Route path="/tra-cuu-ket-qua" element={<TrackPage />} />
          <Route path="*" element={<Result status="404" title="Không tìm thấy trang" extra={<Link to="/"><Button type="primary">Về trang tra cứu</Button></Link>} />} />
        </Routes>
      </main>
      <footer style={{ textAlign: 'center', padding: '16px', fontSize: 13, opacity: 0.7 }}>
        {cfg?.unitName} · Thông tin công khai chỉ gồm địa chỉ và vị trí; không hiển thị thông tin cá nhân.
      </footer>
    </div>
  )
}
