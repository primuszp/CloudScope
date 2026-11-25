#include <ct_icp/odometry.h>
#include <array>
#include <cmath>
#include <cstdint>
#include <filesystem>
#include <fstream>
#include <iomanip>
#include <iostream>
#include <stdexcept>
#include <string>

template<class T> void read(std::ifstream& stream, T& item) {
    if (!stream.read(reinterpret_cast<char*>(&item), sizeof(item)))
        throw std::runtime_error("Truncated scan export");
}

int main(int argc, char** argv) {
    try {
        if (argc != 6) throw std::runtime_error("stonex_ct <scan.bin> <trajectory.csv> <seconds, 0 for full> <group> <default|robust>");
        std::ifstream input(argv[1], std::ios::binary);
        char header[8];
        read(input, header);
        if (std::string(header, sizeof(header)) != "X200XYZ1") throw std::runtime_error("Invalid scan header");
        double limit = std::stod(argv[3]);
        int group = std::stoi(argv[4]);
        std::string profile = argv[5];
        if (group < 1 || group > 20 || !std::isfinite(limit) || limit < 0 || (profile != "default" && profile != "robust"))
            throw std::runtime_error("Invalid grouping, duration or profile");
        if (std::filesystem::exists(argv[2])) throw std::runtime_error("Choose a new output file");
        std::ofstream out(argv[2]);
        if (!out) throw std::runtime_error("Cannot open output file");
        out << "unix_time_utc,x_m,y_m,z_m,qx,qy,qz,qw\n" << std::setprecision(16);
        auto options = profile == "default" ? ct_icp::OdometryOptions::DefaultDrivingProfile()
                                             : ct_icp::OdometryOptions::RobustDrivingProfile();
        options.debug_print = false;
        options.ct_icp_options.debug_print = false;
        options.ct_icp_options.ls_num_threads = 2;
        ct_icp::Odometry estimator(options);
        double origin = 0;
        size_t index = 0;
        while (input.peek() != EOF) {
            std::vector<slam::WPoint3D> points;
            bool reached_limit = false;
            for (int block = 0; block < group && input.peek() != EOF; ++block) {
                double start, end;
                int32_t count;
                read(input, start);
                read(input, end);
                read(input, count);
                if (count < 1 || count > 10000000 || !std::isfinite(start) || !(end > start))
                    throw std::runtime_error("Invalid scan");
                if (index == 0 && block == 0) origin = start;
                if (limit > 0 && end - origin > limit + 1e-6) {
                    reached_limit = true;
                    break;
                }
                const size_t first = points.size();
                points.resize(first + count);
                for (size_t i = first; i < points.size(); ++i) {
                    auto& p = points[i];
                    std::array<float, 4> x;
                    read(input, x);
                    p.raw_point.point = Eigen::Vector3d(x[0], x[1], x[2]);
                    p.world_point = p.raw_point.point;
                    p.raw_point.timestamp = start - origin + x[3];
                    p.index_frame = static_cast<slam::frame_id_t>(index);
                }
            }
            if (points.empty()) break;
            auto cloud = slam::PointCloud::WrapVector(points, slam::WPoint3D::DefaultSchema(), "raw_point");
            cloud.SetTimestampsField({0, "xyzt", "t"});
            auto result = estimator.RegisterFrame(cloud, static_cast<slam::frame_id_t>(index));
            if (!result.success)
                throw std::runtime_error("CT-ICP failed at scan " + std::to_string(index) + ", " +
                    std::to_string(result.number_of_residuals) + " residuals: " + result.error_message);
            const auto& frame = result.frame;
            const auto& p = frame.EndTr();
            const auto& q = frame.EndQuat();
            const double time = origin + frame.end_pose.dest_timestamp;
            if (!out || !p.allFinite() || !q.coeffs().allFinite())
                throw std::runtime_error("Cannot write pose");
            out << time << ',' << p.x() << ',' << p.y() << ',' << p.z()
                << ',' << q.x() << ',' << q.y() << ',' << q.z() << ',' << q.w() << '\n';
            ++index;
            if (index % 1000 == 0) std::cout << index << " scans" << std::endl;
            if (reached_limit) break;
        }
        std::cout << index << " scans\n";
        return index > 1 ? 0 : 2;
    } catch (const std::exception& error) {
        std::cerr << error.what() << '\n';
        return 1;
    }
}
